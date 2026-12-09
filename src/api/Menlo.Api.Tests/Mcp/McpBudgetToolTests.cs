using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Mcp;
using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Mcp;

/// <summary>The budget tools through an MCP client against <c>/mcp</c>, on a real PostgreSQL database.</summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class McpBudgetToolTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}";

    [Test]
    public async Task GivenABudget_WhenAddingACategoryAtTheRootAndOneUnderIt()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid root = (await session.AddCategoryAsync("Home", parentId: null)).Id;

        AddResult child = await session.AddCategoryAsync("Rent", root);
        ToolResult grandchild = await session.CallAsync("add_category", new { year = session.Year, name = "Deposit", parentId = child.Id });
        ToolResult tree = await session.CallAsync("list_categories", new { year = session.Year });

        ItShouldListBothInTheTree();
        ItShouldRefuseAThirdLevel();

        void ItShouldListBothInTheTree()
        {
            JsonElement top = tree.Json.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == root);
            top.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ShouldBe([child.Id]);
        }

        void ItShouldRefuseAThirdLevel() => grandchild.IsError.ShouldBeTrue();
    }

    [Test]
    public async Task GivenACategoryThatExists_WhenAddingItAgain()
    {
        await using Session session = await Session.StartAsync(fixture);
        AddResult first = await session.AddCategoryAsync("Food", parentId: null);

        AddResult again = await session.AddCategoryAsync("  FOOD ", parentId: null);
        ToolResult tree = await session.CallAsync("list_categories", new { year = session.Year });

        ItShouldReturnTheSameCategory();
        ItShouldHaveOnlyOne();

        void ItShouldReturnTheSameCategory() => again.ShouldBe(new AddResult(first.Id, Created: false));

        void ItShouldHaveOnlyOne() => tree.Json.GetArrayLength().ShouldBe(1);
    }

    [Test]
    public async Task GivenATagThatExists_WhenAddingItAgain()
    {
        await using Session session = await Session.StartAsync(fixture);
        string name = Unique("Child");

        ToolResult first = await session.CallAsync("add_beneficiary_tag", new { name });
        ToolResult again = await session.CallAsync("add_beneficiary_tag", new { name = name.ToUpperInvariant() });
        ToolResult tags = await session.CallAsync("list_beneficiary_tags", new { });

        ItShouldReturnTheSameTag();
        ItShouldHaveOnlyOne();

        void ItShouldReturnTheSameTag() => again.Json.GetProperty("id").GetGuid().ShouldBe(first.Json.GetProperty("id").GetGuid());

        void ItShouldHaveOnlyOne() => tags.Json.EnumerateArray()
            .Count(t => string.Equals(t.GetProperty("name").GetString(), name, StringComparison.OrdinalIgnoreCase)).ShouldBe(1);
    }

    [Test]
    public async Task GivenALowestLevelCategory_WhenAddingALine()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid category = (await session.AddCategoryAsync("Kids", parentId: null)).Id;
        Guid tag = (await session.CallAsync("add_beneficiary_tag", new { name = Unique("Child") })).Json.GetProperty("id").GetGuid();

        AddResult line = await session.AddLineAsync(category, "School fees", Payers(session.Member.Id.Value, 100), new { tagId = tag }, canBeCut: true);
        (LineDto dto, Guid? createdBy) = await session.ReadLineAsync(line.Id);

        ItShouldBeReadBackWithTheValues();
        ItShouldShowTheSignedInUser();

        void ItShouldBeReadBackWithTheValues() => dto.ShouldSatisfyAllConditions(
            d => d.CategoryId.ShouldBe(category),
            d => d.Name.ShouldBe("School fees"),
            d => d.Direction.ShouldBe(LineDirection.Expense),
            d => d.LineType.ShouldBe(LineType.Fixed),
            d => d.Payers.ShouldBe([new PayerDto(session.Member.Id.Value, 100)]),
            d => d.Beneficiary.ShouldBe(new BeneficiaryDto(TagId: tag)),
            d => d.CanBeCut.ShouldBeTrue());

        void ItShouldShowTheSignedInUser() => createdBy.ShouldBe(session.Member.Id.Value);
    }

    [Test]
    public async Task GivenALineThatExists_WhenAddingItAgain()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid category = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        AddResult first = await session.AddLineAsync(category, "Rent", Payers(session.Member.Id.Value, 100), new { household = true });

        ToolResult again = await session.CallAsync("add_line", LineArguments(session.Year, category, " rent ", Payers(session.Member.Id.Value, 100), new { household = true }, canBeCut: true));

        ItShouldReturnTheSameLineAsIs();

        void ItShouldReturnTheSameLineAsIs() => again.Json.ShouldSatisfyAllConditions(
            j => j.GetProperty("id").GetGuid().ShouldBe(first.Id),
            j => j.GetProperty("created").GetBoolean().ShouldBeFalse());
    }

    [Test]
    public async Task GivenALineThatCantBeAdded_WhenAddingIt()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid parent = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        await session.AddCategoryAsync("Rent", parent);
        Guid leaf = (await session.AddCategoryAsync("Water", parentId: null)).Id;

        ToolResult unknownPayer = await session.CallAsync("add_line", LineArguments(session.Year, leaf, "A", Payers(Guid.NewGuid(), 100), new { household = true }));
        ToolResult ninety = await session.CallAsync("add_line", LineArguments(session.Year, leaf, "B", Payers(session.Member.Id.Value, 90), new { household = true }));
        ToolResult notLowest = await session.CallAsync("add_line", LineArguments(session.Year, parent, "C", Payers(session.Member.Id.Value, 100), new { household = true }));

        unknownPayer.IsError.ShouldBeTrue();
        ninety.IsError.ShouldBeTrue();
        notLowest.IsError.ShouldBeTrue();
        notLowest.Text.ShouldContain("Budget.");
    }

    [Test]
    public async Task GivenMembersAndAnUnknownYear_WhenCallingTheTools()
    {
        await using Session session = await Session.StartAsync(fixture);

        ToolResult members = await session.CallAsync("list_members", new { });
        ToolResult noYear = await session.CallAsync("list_categories", new { year = TestYears.LastBudgetYear + 1 });
        ToolResult noYearAdd = await session.CallAsync("add_category", new { year = TestYears.Next(), name = "X" });

        ItShouldListTheSignedInMember();
        ItShouldSayToCreateTheBudgetFirst();

        void ItShouldListTheSignedInMember() => members.Json.EnumerateArray()
            .Select(m => m.GetProperty("userId").GetGuid()).ShouldContain(session.Member.Id.Value);

        void ItShouldSayToCreateTheBudgetFirst() => noYear.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            _ => noYearAdd.IsError.ShouldBeTrue(),
            _ => noYearAdd.Text.ShouldContain("Create the budget in Menlo first"));
    }

    [Test]
    public async Task GivenLines_WhenCommittingFromJanuaryAndThenFromMarch()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();

        ToolResult january = await session.CommitAsync(1, new[] { new { lineId = rent, amount = "2000.00" }, new { lineId = water, amount = "300" } });
        ToolResult march = await session.CommitAsync(3, new[] { new { lineId = rent, amount = "2200.50" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);

        ItShouldAnswerWithTheRecalculatedMonths();
        ItShouldPlanTheJanuaryAmountForJanuaryAndFebruary();
        ItShouldPlanTheMarchAmountFromMarch();
        ItShouldLeaveTheOtherLineAlone();
        ItShouldRecordTheSignedInMember();

        void ItShouldAnswerWithTheRecalculatedMonths() => january.Json.EnumerateArray().Select(l => l.GetProperty("lineId").GetGuid()).ShouldBe([rent, water], ignoreOrder: true);

        void ItShouldPlanTheJanuaryAmountForJanuaryAndFebruary() => session.Months(plan, rent).Take(2).ShouldAllBe(m => m == 2000m);

        void ItShouldPlanTheMarchAmountFromMarch() => session.Months(plan, rent).Skip(2).ShouldAllBe(m => m == 2200.5m);

        void ItShouldLeaveTheOtherLineAlone() => session.Months(plan, water).ShouldAllBe(m => m == 300m);

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(session.Member.Id.Value);
    }

    [Test]
    public async Task GivenALineWithAMonthlyAmount_WhenAddingASeasonalVariation()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "300" } })).IsError.ShouldBeFalse();

        ToolResult added = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6, 7, 8 }, percent = (decimal?)25m, amount = (string?)null } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);

        ItShouldAnswerWithTheVariationAndWhatTheLineNowPlans();
        ItShouldRaiseTheLineInThoseMonthsOnly();
        ItShouldLeaveTheOtherLineAlone();
        ItShouldListTheVariationOnTheLine();
        ItShouldRecordTheSignedInMember();

        void ItShouldAnswerWithTheVariationAndWhatTheLineNowPlans()
        {
            added.IsError.ShouldBeFalse(added.Text);
            JsonElement item = added.Json.EnumerateArray().ShouldHaveSingleItem();
            item.GetProperty("id").GetGuid().ShouldNotBe(Guid.Empty);
            item.GetProperty("lineId").GetGuid().ShouldBe(rent);
            item.GetProperty("created").GetBoolean().ShouldBeTrue();
            item.GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal())
                .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1250m, 1250m, 1250m, 1000m, 1000m, 1000m, 1000m]);
        }

        void ItShouldRaiseTheLineInThoseMonthsOnly() => session.Months(plan, rent)
            .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1250m, 1250m, 1250m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldLeaveTheOtherLineAlone() => session.Months(plan, water).ShouldAllBe(m => m == 300m);

        void ItShouldListTheVariationOnTheLine() => session.Variations(plan, rent).ShouldHaveSingleItem();

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(session.Member.Id.Value);
    }

    [Test]
    public async Task GivenAVariationOnALine_WhenAddingTheSameOneAgainAndADifferentRate()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        ToolResult first = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 12, 1 }, percent = (decimal?)null, amount = (string?)"200.00" } });

        ToolResult again = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 1, 12 }, percent = (decimal?)null, amount = (string?)"200" } });
        ToolResult different = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 12, 1 }, percent = (decimal?)null, amount = (string?)"50" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldSkipTheIdenticalOneAndAnswerWithTheExistingVariation();
        ItShouldAddTheDifferentRateAndStackIt();

        void ItShouldSkipTheIdenticalOneAndAnswerWithTheExistingVariation() => again.ShouldSatisfyAllConditions(
            a => a.IsError.ShouldBeFalse(a.Text),
            a => a.Json[0].GetProperty("created").GetBoolean().ShouldBeFalse(),
            a => a.Json[0].GetProperty("id").GetGuid().ShouldBe(first.Json[0].GetProperty("id").GetGuid()),
            a => a.Json[0].GetProperty("months")[0].GetProperty("planned").GetDecimal().ShouldBe(1200m));

        void ItShouldAddTheDifferentRateAndStackIt() => different.ShouldSatisfyAllConditions(
            d => d.IsError.ShouldBeFalse(d.Text),
            d => d.Json[0].GetProperty("created").GetBoolean().ShouldBeTrue(),
            d => session.Variations(plan, rent).Count().ShouldBe(2),
            _ => session.Months(plan, rent)[0].ShouldBe(1250m),
            _ => session.Months(plan, rent)[11].ShouldBe(1250m),
            _ => session.Months(plan, rent)[5].ShouldBe(1000m));
    }

    [Test]
    public async Task GivenABatchWithAnEventLineAPercentageBelowMinus100AndAnUnknownLine_WhenAddingSeasonalVariations()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid bonus = (await session.AddLineAsync(category, "Bonus", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.AddSeasonalAsync(new[]
        {
            new { lineId = rent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = bonus, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = rent, months = new[] { 7 }, percent = (decimal?)-101m, amount = (string?)null },
            new { lineId = unknown, months = new[] { 7 }, percent = (decimal?)10m, amount = (string?)null },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedAndListEveryRefusedItem();
        ItShouldSaveNothing();

        void ItShouldBeRefusedAndListEveryRefusedItem() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("Nothing was saved"),
            r => r.Text.ShouldContain("3 items were refused"),
            r => r.Text.ShouldContain($"line {bonus}"),
            r => r.Text.ShouldContain("event line"),
            r => r.Text.ShouldContain("below -100"),
            r => r.Text.ShouldContain($"line {unknown}"),
            r => r.Text.ShouldContain("No such line"));

        void ItShouldSaveNothing() => session.ShouldSatisfyAllConditions(
            s => s.Variations(plan, rent).ShouldBeEmpty(),
            s => s.Months(plan, rent).ShouldAllBe(m => m == 1000m));
    }

    [Test]
    public async Task GivenItemsThatBreakTheRules_WhenAddingSeasonalVariations()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        ToolResult both = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)"100" } });
        ToolResult neither = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6 }, percent = (decimal?)null, amount = (string?)null } });
        ToolResult noMonths = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = Array.Empty<int>(), percent = (decimal?)10m, amount = (string?)null } });
        ToolResult repeated = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6, 6 }, percent = (decimal?)10m, amount = (string?)null } });
        ToolResult badMonth = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 13 }, percent = (decimal?)10m, amount = (string?)null } });
        ToolResult badAmount = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6 }, percent = (decimal?)null, amount = (string?)"1.234" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseEachOne();
        ItShouldSaveNothing();

        void ItShouldRefuseEachOne() => new[] { both, neither, noMonths, repeated, badMonth, badAmount }.ShouldAllBe(r => r.IsError && r.Text.Contains("Nothing was saved") && r.Text.Contains($"line {rent}"));

        void ItShouldSaveNothing() => session.Variations(plan, rent).ShouldBeEmpty();
    }

    [Test]
    public async Task GivenTheYearIsUnderWay_WhenAddingSeasonalVariationsNamingPastMonths()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 6, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(6, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();

        ToolResult past = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 2, 3 }, percent = (decimal?)10m, amount = (string?)null } });
        ToolResult partlyPast = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 3, 7 }, percent = (decimal?)null, amount = (string?)"-150.50" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseMonthsAllBeforeTheCurrentMonth();
        ItShouldApplyToTheOpenMonthsOnly();

        void ItShouldRefuseMonthsAllBeforeTheCurrentMonth() => past.ShouldSatisfyAllConditions(
            p => p.IsError.ShouldBeTrue(),
            p => p.Text.ShouldContain("before the current month"));

        void ItShouldApplyToTheOpenMonthsOnly() => partlyPast.ShouldSatisfyAllConditions(
            p => p.IsError.ShouldBeFalse(p.Text),
            p => p.Json[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("month").GetInt32()).ShouldBe([6, 7, 8, 9, 10, 11, 12]),
            _ => session.Months(plan, rent)[6].ShouldBe(849.5m),
            _ => session.Months(plan, rent)[5].ShouldBe(1000m),
            _ => session.Months(plan, rent)[2].ShouldBe(0m));
    }

    [Test]
    public async Task GivenAStaleOrMissingVersion_WhenAddingSeasonalVariations()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        string version = await session.ReadVersionAsync();
        object[] items = [new { lineId = rent, months = new[] { 6 }, percent = 10m }];
        await session.ChangeInTheAppAsync();

        ToolResult stale = await session.CallAsync("add_seasonal_variations", new { year = session.Year, version, items });
        ToolResult omitted = await session.CallAsync("add_seasonal_variations", new { year = session.Year, items });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedToReadAgain();
        ItShouldSaveNothing();

        void ItShouldBeRefusedToReadAgain() => new[] { stale, omitted }.ShouldAllBe(r => r.IsError && r.Text.Contains("The budget changed since you read it. Call get_budget again."));

        void ItShouldSaveNothing() => session.Variations(plan, rent).ShouldBeEmpty();
    }

    [Test]
    public async Task GivenTheBudgetChangedBetweenTheCheckAndTheSave_WhenAddingSeasonalVariations()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        Result<IReadOnlyList<SeasonalVariationBatchResult>, BudgetError> result = await session.AddSeasonalAfterAChangeAsync(rent);

        result.ShouldSatisfyAllConditions(
            r => r.IsFailure.ShouldBeTrue(),
            r => r.Error.ShouldBeOfType<BudgetChangedError>());
    }

    [Test]
    public async Task GivenNoTriggerOfTheName_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "300" } })).IsError.ShouldBeFalse();

        ToolResult added = await session.AddTriggeredAsync(
            new { name = "  New job ", expectedMonth = 9 },
            new[] { new { lineId = rent, percent = (decimal?)10m, amount = (string?)null }, new { lineId = water, percent = (decimal?)null, amount = (string?)"-50.00" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);

        ItShouldCreateTheTriggerAndAnswerWithIt();
        ItShouldAnswerWithEachChangeAndWhatItsLineNowPlans();
        ItShouldChangeEachLineFromTheTriggersMonth();
        ItShouldListTheTriggerOnce();
        ItShouldRecordTheSignedInMember();

        void ItShouldCreateTheTriggerAndAnswerWithIt() => added.ShouldSatisfyAllConditions(
            a => a.IsError.ShouldBeFalse(a.Text),
            a => a.Json.GetProperty("triggerCreated").GetBoolean().ShouldBeTrue(),
            a => a.Json.GetProperty("triggerId").GetGuid().ShouldBe(plan.Json.GetProperty("triggers").EnumerateArray().Single().GetProperty("id").GetGuid()));

        void ItShouldAnswerWithEachChangeAndWhatItsLineNowPlans()
        {
            JsonElement[] items = [.. added.Json.GetProperty("items").EnumerateArray()];
            items.Select(i => i.GetProperty("lineId").GetGuid()).ShouldBe([rent, water]);
            items.ShouldAllBe(i => i.GetProperty("created").GetBoolean() && i.GetProperty("id").GetGuid() != Guid.Empty);
            items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal())
                .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m]);
        }

        void ItShouldChangeEachLineFromTheTriggersMonth() => session.ShouldSatisfyAllConditions(
            s => s.Months(plan, rent).ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m]),
            s => s.Months(plan, water).ShouldBe([300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 250m, 250m, 250m, 250m]));

        void ItShouldListTheTriggerOnce() => plan.Json.GetProperty("triggers").EnumerateArray().Single().ShouldSatisfyAllConditions(
            t => t.GetProperty("name").GetString().ShouldBe("New job"),
            t => t.GetProperty("expectedMonth").GetInt32().ShouldBe(9));

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(session.Member.Id.Value);
    }

    [Test]
    public async Task GivenATriggerOfTheNameInTheSameMonth_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        Guid existing = await session.AddTriggerInTheAppAsync("New job", 9);

        ToolResult added = await session.AddTriggeredAsync(new { name = "new JOB", expectedMonth = 9 }, new[] { new { lineId = rent, percent = (decimal?)10m, amount = (string?)null } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldReuseTheTrigger();
        ItShouldNotAddAnother();

        void ItShouldReuseTheTrigger() => added.ShouldSatisfyAllConditions(
            a => a.IsError.ShouldBeFalse(a.Text),
            a => a.Json.GetProperty("triggerCreated").GetBoolean().ShouldBeFalse(),
            a => a.Json.GetProperty("triggerId").GetGuid().ShouldBe(existing),
            a => a.Json.GetProperty("items")[0].GetProperty("created").GetBoolean().ShouldBeTrue());

        void ItShouldNotAddAnother() => plan.Json.GetProperty("triggers").GetArrayLength().ShouldBe(1);
    }

    [Test]
    public async Task GivenATriggerOfTheNameInAnotherMonth_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        await session.AddTriggerInTheAppAsync("New job", 9);

        ToolResult clash = await session.AddTriggeredAsync(new { name = "New job", expectedMonth = 10 }, new[] { new { lineId = rent, percent = (decimal?)10m, amount = (string?)null } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedNamingTheExistingTriggerAndItsMonth();
        ItShouldChangeNothing();

        void ItShouldBeRefusedNamingTheExistingTriggerAndItsMonth() => clash.ShouldSatisfyAllConditions(
            c => c.IsError.ShouldBeTrue(),
            c => c.Text.ShouldContain("Nothing was saved"),
            c => c.Text.ShouldContain("'New job'"),
            c => c.Text.ShouldContain("month 9"));

        void ItShouldChangeNothing() => session.ShouldSatisfyAllConditions(
            s => plan.Json.GetProperty("triggers").GetArrayLength().ShouldBe(1),
            s => s.Months(plan, rent).ShouldAllBe(m => m == 1000m),
            s => s.ConditionalChanges(plan, rent).ShouldBeEmpty());
    }

    [Test]
    public async Task GivenTheSameCallMadeTwice_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        object trigger = new { name = "New job", expectedMonth = 9 };
        ToolResult first = await session.AddTriggeredAsync(trigger, new[] { new { lineId = rent, percent = (decimal?)null, amount = (string?)"200" } });

        ToolResult again = await session.AddTriggeredAsync(trigger, new[] { new { lineId = rent, percent = (decimal?)null, amount = (string?)"200.00" } });
        ToolResult different = await session.AddTriggeredAsync(trigger, new[] { new { lineId = rent, percent = (decimal?)null, amount = (string?)"50" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldSkipTheIdenticalChangeAndAnswerWithTheExistingOne();
        ItShouldAddTheDifferentRateAndStackIt();

        void ItShouldSkipTheIdenticalChangeAndAnswerWithTheExistingOne() => again.ShouldSatisfyAllConditions(
            a => a.IsError.ShouldBeFalse(a.Text),
            a => a.Json.GetProperty("triggerCreated").GetBoolean().ShouldBeFalse(),
            a => a.Json.GetProperty("items")[0].GetProperty("created").GetBoolean().ShouldBeFalse(),
            a => a.Json.GetProperty("items")[0].GetProperty("id").GetGuid().ShouldBe(first.Json.GetProperty("items")[0].GetProperty("id").GetGuid()),
            a => a.Json.GetProperty("items")[0].GetProperty("months")[8].GetProperty("planned").GetDecimal().ShouldBe(1200m));

        void ItShouldAddTheDifferentRateAndStackIt() => different.ShouldSatisfyAllConditions(
            d => d.IsError.ShouldBeFalse(d.Text),
            d => d.Json.GetProperty("items")[0].GetProperty("created").GetBoolean().ShouldBeTrue(),
            _ => session.ConditionalChanges(plan, rent).Count().ShouldBe(2),
            _ => session.Months(plan, rent)[8].ShouldBe(1250m),
            _ => session.Months(plan, rent)[7].ShouldBe(1000m));
    }

    [Test]
    public async Task GivenABatchWithAnEventLineAPercentageBelowMinus100AndAnUnknownLine_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid bonus = (await session.AddLineAsync(category, "Bonus", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.AddTriggeredAsync(
            new { name = "New job", expectedMonth = 9 },
            new[]
            {
                new { lineId = rent, percent = (decimal?)10m, amount = (string?)null },
                new { lineId = bonus, percent = (decimal?)10m, amount = (string?)null },
                new { lineId = rent, percent = (decimal?)-101m, amount = (string?)null },
                new { lineId = unknown, percent = (decimal?)10m, amount = (string?)null },
            });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedAndListEveryRefusedItem();
        ItShouldCreateNoTriggerAndSaveNothing();

        void ItShouldBeRefusedAndListEveryRefusedItem() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("Nothing was saved"),
            r => r.Text.ShouldContain("3 items were refused"),
            r => r.Text.ShouldContain($"line {bonus}"),
            r => r.Text.ShouldContain("event line"),
            r => r.Text.ShouldContain("below -100"),
            r => r.Text.ShouldContain($"line {unknown}"),
            r => r.Text.ShouldContain("No such line"));

        void ItShouldCreateNoTriggerAndSaveNothing() => session.ShouldSatisfyAllConditions(
            s => plan.Json.GetProperty("triggers").GetArrayLength().ShouldBe(0),
            s => s.ConditionalChanges(plan, rent).ShouldBeEmpty(),
            s => s.Months(plan, rent).ShouldAllBe(m => m == 1000m));
    }

    [Test]
    public async Task GivenItemsAndTriggersThatBreakTheRules_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 6, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(6, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        object[] ok = [new { lineId = rent, percent = 10m }];

        ToolResult both = await session.AddTriggeredAsync(new { name = "A", expectedMonth = 9 }, new[] { new { lineId = rent, percent = (decimal?)10m, amount = (string?)"100" } });
        ToolResult neither = await session.AddTriggeredAsync(new { name = "A", expectedMonth = 9 }, new[] { new { lineId = rent, percent = (decimal?)null, amount = (string?)null } });
        ToolResult badAmount = await session.AddTriggeredAsync(new { name = "A", expectedMonth = 9 }, new[] { new { lineId = rent, percent = (decimal?)null, amount = (string?)"1.234" } });
        ToolResult past = await session.CallAsync("add_triggered_changes", new { year = session.Year, version = await session.ReadVersionAsync(), trigger = new { name = "A", expectedMonth = 3 }, items = ok });
        ToolResult badMonth = await session.CallAsync("add_triggered_changes", new { year = session.Year, version = await session.ReadVersionAsync(), trigger = new { name = "A", expectedMonth = 13 }, items = ok });
        ToolResult blankName = await session.CallAsync("add_triggered_changes", new { year = session.Year, version = await session.ReadVersionAsync(), trigger = new { name = " ", expectedMonth = 9 }, items = ok });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseEachOne();
        ItShouldSaveNothing();

        void ItShouldRefuseEachOne()
        {
            new[] { both, neither, badAmount }.ShouldAllBe(r => r.IsError && r.Text.Contains("Nothing was saved") && r.Text.Contains($"line {rent}"));
            past.ShouldSatisfyAllConditions(p => p.IsError.ShouldBeTrue(), p => p.Text.ShouldContain("before the current month"));
            new[] { badMonth, blankName }.ShouldAllBe(r => r.IsError && r.Text.Contains("Nothing was saved"));
        }

        void ItShouldSaveNothing() => session.ShouldSatisfyAllConditions(
            s => plan.Json.GetProperty("triggers").GetArrayLength().ShouldBe(0),
            s => s.ConditionalChanges(plan, rent).ShouldBeEmpty());
    }

    [Test]
    public async Task GivenAStaleOrMissingVersion_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        string version = await session.ReadVersionAsync();
        object[] items = [new { lineId = rent, percent = 10m }];
        object trigger = new { name = "New job", expectedMonth = 9 };
        await session.ChangeInTheAppAsync();

        ToolResult stale = await session.CallAsync("add_triggered_changes", new { year = session.Year, version, trigger, items });
        ToolResult omitted = await session.CallAsync("add_triggered_changes", new { year = session.Year, trigger, items });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedToReadAgain();
        ItShouldSaveNothing();

        void ItShouldBeRefusedToReadAgain() => new[] { stale, omitted }.ShouldAllBe(r => r.IsError && r.Text.Contains("The budget changed since you read it. Call get_budget again."));

        void ItShouldSaveNothing() => plan.Json.GetProperty("triggers").GetArrayLength().ShouldBe(0);
    }

    [Test]
    public async Task GivenTheBudgetChangedBetweenTheCheckAndTheSave_WhenAddingTriggeredChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        Result<TriggeredChangesResult, BudgetError> result = await session.AddTriggeredAfterAChangeAsync(rent);

        result.ShouldSatisfyAllConditions(
            r => r.IsFailure.ShouldBeTrue(),
            r => r.Error.ShouldBeOfType<BudgetChangedError>());
    }

    [Test]
    public async Task GivenASeasonalVariationAndTheYearIsUnderWay_WhenRemovingIt()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 2, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(2, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        ToolResult added = await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 2, 3, 6, 7 }, percent = (decimal?)50m, amount = (string?)null } });
        Guid variation = added.Json[0].GetProperty("id").GetGuid();
        session.Clock!.SetUtcNow(new DateTimeOffset(session.Year, 4, 10, 8, 0, 0, TimeSpan.Zero));
        Guid someoneElse = Guid.NewGuid();
        await session.StampModifiedByAsync(someoneElse);
        (await session.ReadBudgetModifiedByAsync()).ShouldBe(someoneElse);

        ToolResult removed = await session.RemoveAdjustmentsAsync(variation);
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadBudgetModifiedByAsync();

        ItShouldAnswerWithWhatTheLineNowPlansFromTheCurrentMonth();
        ItShouldPutTheOpenMonthsBackToTheBaseline();
        ItShouldKeepWhatThePastMonthsPlanned();
        ItShouldRemoveTheVariation();
        ItShouldRecordTheSignedInMember();

        void ItShouldAnswerWithWhatTheLineNowPlansFromTheCurrentMonth() => removed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetArrayLength().ShouldBe(1),
            r => r.Json[0].GetProperty("id").GetGuid().ShouldBe(variation),
            r => r.Json[0].GetProperty("lineId").GetGuid().ShouldBe(rent),
            r => r.Json[0].GetProperty("kind").GetString().ShouldBe("seasonalVariation"),
            r => r.Json[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("month").GetInt32()).ShouldBe([4, 5, 6, 7, 8, 9, 10, 11, 12]),
            r => r.Json[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal()).ShouldAllBe(p => p == 1000m));

        void ItShouldPutTheOpenMonthsBackToTheBaseline() => session.Months(plan, rent).Skip(3).ShouldAllBe(m => m == 1000m);

        void ItShouldKeepWhatThePastMonthsPlanned() => session.Months(plan, rent).Take(3).ShouldBe([0m, 1500m, 1500m]);

        void ItShouldRemoveTheVariation() => session.Variations(plan, rent).ShouldBeEmpty();

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(session.Member.Id.Value);
    }

    [Test]
    public async Task GivenTheOnlyChangeOfATrigger_WhenRemovingIt()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "300" } })).IsError.ShouldBeFalse();
        ToolResult added = await session.AddTriggeredAsync(new { name = "New job", expectedMonth = 9 }, new[] { new { lineId = rent, percent = (decimal?)10m, amount = (string?)null } });
        Guid change = added.Json.GetProperty("items")[0].GetProperty("id").GetGuid();
        Guid trigger = added.Json.GetProperty("triggerId").GetGuid();

        ToolResult removed = await session.RemoveAdjustmentsAsync(change);
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldAnswerWithTheChangeAndItsLine();
        ItShouldPutTheLineBackToTheBaseline();
        ItShouldLeaveTheTriggerInTheBudget();
        ItShouldLeaveOtherLinesAlone();

        void ItShouldAnswerWithTheChangeAndItsLine() => removed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json[0].GetProperty("id").GetGuid().ShouldBe(change),
            r => r.Json[0].GetProperty("lineId").GetGuid().ShouldBe(rent),
            r => r.Json[0].GetProperty("kind").GetString().ShouldBe("triggeredChange"),
            r => r.Json[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal()).ShouldAllBe(p => p == 1000m));

        void ItShouldPutTheLineBackToTheBaseline() => session.ShouldSatisfyAllConditions(
            s => s.ConditionalChanges(plan, rent).ShouldBeEmpty(),
            s => s.Months(plan, rent).ShouldAllBe(m => m == 1000m));

        void ItShouldLeaveTheTriggerInTheBudget() => plan.Json.GetProperty("triggers").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ShouldBe([trigger]);

        void ItShouldLeaveOtherLinesAlone() => session.Months(plan, water).ShouldAllBe(m => m == 300m);
    }

    [Test]
    public async Task GivenASeasonalVariationAndATriggeredChangeOnOneLine_WhenRemovingBoth()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        Guid variation = (await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)null } })).Json[0].GetProperty("id").GetGuid();
        Guid change = (await session.AddTriggeredAsync(new { name = "New job", expectedMonth = 9 }, new[] { new { lineId = rent, percent = (decimal?)10m, amount = (string?)null } })).Json.GetProperty("items")[0].GetProperty("id").GetGuid();

        ToolResult removed = await session.RemoveAdjustmentsAsync(change, variation, change);
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldAnswerEachDistinctIdInOrder();
        ItShouldRemoveBothAndRecalculateTheLine();

        void ItShouldAnswerEachDistinctIdInOrder() => removed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([change, variation]));

        void ItShouldRemoveBothAndRecalculateTheLine() => session.ShouldSatisfyAllConditions(
            s => s.Variations(plan, rent).ShouldBeEmpty(),
            s => s.ConditionalChanges(plan, rent).ShouldBeEmpty(),
            s => s.Months(plan, rent).ShouldAllBe(m => m == 1000m));
    }

    [Test]
    public async Task GivenAnUnknownIdAndAnIdOfAnotherYearsBudget_WhenRemovingAdjustments()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        await using Session other = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (_, Guid otherRent, _) = await other.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        (await other.CommitAsync(1, new[] { new { lineId = otherRent, amount = "1000" } })).IsError.ShouldBeFalse();
        Guid mine = (await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)null } })).Json[0].GetProperty("id").GetGuid();
        Guid theirs = (await other.AddSeasonalAsync(new[] { new { lineId = otherRent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)null } })).Json[0].GetProperty("id").GetGuid();
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.RemoveAdjustmentsAsync(mine, unknown, theirs);
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult otherPlan = await other.CallAsync("get_budget", new { year = other.Year });
        IReadOnlyList<JsonElement> refused = [.. RefusedItems(result)];

        ItShouldBeRefusedAndSaveNothing();
        ItShouldListEveryBadIdAndNotTheGoodOne();
        ItShouldLeaveTheOtherBudgetAlone();

        void ItShouldBeRefusedAndSaveNothing() => session.ShouldSatisfyAllConditions(
            _ => result.IsError.ShouldBeTrue(),
            _ => result.Text.ShouldContain("Nothing was saved"),
            s => s.Variations(plan, rent).Select(v => v.GetProperty("id").GetGuid()).ShouldBe([mine]),
            s => s.Months(plan, rent)[5].ShouldBe(1100m));

        void ItShouldListEveryBadIdAndNotTheGoodOne() => result.ShouldSatisfyAllConditions(
            _ => refused.Count.ShouldBe(2),
            r => r.Text.ShouldContain(unknown.ToString()),
            r => r.Text.ShouldContain(theirs.ToString()),
            r => r.Text.ShouldNotContain($"id {mine}"));

        void ItShouldLeaveTheOtherBudgetAlone() => other.Variations(otherPlan, otherRent).Select(v => v.GetProperty("id").GetGuid()).ShouldBe([theirs]);
    }

    [Test]
    public async Task GivenAStaleOrMissingVersion_WhenRemovingAdjustments()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid variation = (await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)null } })).Json[0].GetProperty("id").GetGuid();
        string version = await session.ReadVersionAsync();
        await session.ChangeInTheAppAsync();
        Guid[] ids = [variation];

        ToolResult stale = await session.CallAsync("remove_budget_adjustments", new { year = session.Year, version, ids });
        ToolResult omitted = await session.CallAsync("remove_budget_adjustments", new { year = session.Year, ids });
        ToolResult none = await session.CallAsync("remove_budget_adjustments", new { year = session.Year, version = await session.ReadVersionAsync(), ids = Array.Empty<Guid>() });
        ToolResult noYear = await session.CallAsync("remove_budget_adjustments", new { year = session.Year + 500, version, ids });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedToReadAgain();
        ItShouldRefuseNoIdsAndAYearWithNoBudget();
        ItShouldSaveNothing();

        void ItShouldBeRefusedToReadAgain() => new[] { stale, omitted }.ShouldAllBe(r => r.IsError && r.Text.Contains("The budget changed since you read it. Call get_budget again."));

        void ItShouldRefuseNoIdsAndAYearWithNoBudget() => new[] { none, noYear }.ShouldAllBe(r => r.IsError);

        void ItShouldSaveNothing() => session.Variations(plan, rent).Select(v => v.GetProperty("id").GetGuid()).ShouldBe([variation]);
    }

    [Test]
    public async Task GivenTheBudgetChangedBetweenTheCheckAndTheSave_WhenRemovingAdjustments()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid variation = (await session.AddSeasonalAsync(new[] { new { lineId = rent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)null } })).Json[0].GetProperty("id").GetGuid();

        Result<IReadOnlyList<AdjustmentRemovalResult>, BudgetError> result = await session.RemoveAfterAChangeAsync(variation);

        result.ShouldSatisfyAllConditions(
            r => r.IsFailure.ShouldBeTrue(),
            r => r.Error.ShouldBeOfType<BudgetChangedError>());
    }

    [Test]
    public async Task GivenLinesWithSeasonalVariationsAndTriggeredChanges_WhenReadingTheBudget()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        (Guid later, Guid sooner) = await session.AddTriggersAndAdjustmentsAsync(rent, water);

        ToolResult budget = await session.CallAsync("get_budget", new { year = session.Year });
        JsonElement[] lines = [.. budget.Json.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("lines").EnumerateArray())];
        JsonElement rentLine = lines.Single(l => l.GetProperty("id").GetGuid() == rent);
        JsonElement waterLine = lines.Single(l => l.GetProperty("id").GetGuid() == water);
        JsonElement[] triggers = [.. budget.Json.GetProperty("triggers").EnumerateArray()];

        ItShouldListTheSeasonalVariationWithItsRateAndMonths();
        ItShouldListTheTriggeredChangeWithItsRateAndTrigger();
        ItShouldListTheTriggersEarliestMonthFirst();
        ItShouldListTheTriggerEachTriggeredChangeNames();

        void ItShouldListTheSeasonalVariationWithItsRateAndMonths() => rentLine.GetProperty("seasonalVariations").EnumerateArray().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            v => v.GetProperty("id").GetGuid().ShouldNotBe(Guid.Empty),
            v => v.GetProperty("percent").GetDecimal().ShouldBe(25m),
            v => v.GetProperty("months").EnumerateArray().Select(m => m.GetInt32()).ShouldBe([6, 7]));

        void ItShouldListTheTriggeredChangeWithItsRateAndTrigger() => waterLine.GetProperty("conditionalChanges").EnumerateArray().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.GetProperty("id").GetGuid().ShouldNotBe(Guid.Empty),
            c => c.GetProperty("percent").GetDecimal().ShouldBe(10m),
            c => c.GetProperty("triggerId").GetGuid().ShouldBe(later));

        void ItShouldListTheTriggersEarliestMonthFirst() => triggers.Select(t => t.GetProperty("id").GetGuid()).ShouldBe([sooner, later]);

        void ItShouldListTheTriggerEachTriggeredChangeNames()
        {
            JsonElement named = triggers.Single(t => t.GetProperty("id").GetGuid() == waterLine.GetProperty("conditionalChanges")[0].GetProperty("triggerId").GetGuid());
            named.ShouldSatisfyAllConditions(
                t => t.GetProperty("name").GetString().ShouldBe("New job"),
                t => t.GetProperty("expectedMonth").GetInt32().ShouldBe(9),
                t => t.GetProperty("state").ValueKind.ShouldNotBe(JsonValueKind.Undefined));
        }
    }

    [Test]
    public async Task GivenABudgetWithNoTriggers_WhenReadingTheBudget()
    {
        await using Session session = await Session.StartAsync(fixture);

        ToolResult budget = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldListNoTriggers();

        void ItShouldListNoTriggers() => budget.Json.GetProperty("triggers").GetArrayLength().ShouldBe(0);
    }

    [Test]
    public async Task GivenABudget_WhenReadingItTwiceAndThenChangingIt()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        ToolResult first = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult second = await session.CallAsync("get_budget", new { year = session.Year });
        await session.CommitAsync(1, new[] { new { lineId = rent, amount = "2000" } });
        ToolResult changed = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldReturnAVersion();
        ItShouldReturnTheSameVersionWhenNothingChanged();
        ItShouldReturnAnotherVersionAfterAChange();

        void ItShouldReturnAVersion() => first.Json.GetProperty("version").GetString().ShouldNotBeNullOrWhiteSpace();

        void ItShouldReturnTheSameVersionWhenNothingChanged() => second.Json.GetProperty("version").GetString().ShouldBe(first.Json.GetProperty("version").GetString());

        void ItShouldReturnAnotherVersionAfterAChange() => changed.Json.GetProperty("version").GetString().ShouldNotBe(first.Json.GetProperty("version").GetString());
    }

    [Test]
    public async Task GivenAYearWithNoBudget_WhenReadingTheBudget()
    {
        await using Session session = await Session.StartAsync(fixture);

        ToolResult noYear = await session.CallAsync("get_budget", new { year = session.Year + 500 });

        ItShouldBeRefused();

        void ItShouldBeRefused() => noYear.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("Create the budget in Menlo first"));
    }

    [Test]
    public async Task GivenTheCurrentMonthIsMarch_WhenCommittingFromFebruary()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 3, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        ToolResult february = await session.CommitAsync(2, new[] { new { lineId = rent, amount = "100" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedWithTheReason();
        ItShouldWriteNothing();

        void ItShouldBeRefusedWithTheReason() => february.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Budget."));

        void ItShouldWriteNothing() => session.Months(plan, rent).ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task GivenACommit_WhenReadingThePlanAndThenSavingTheCategoryAsThePageDoes()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, _) = await session.AddTwoLinesAsync();

        await session.CommitAsync(1, new[] { new { lineId = rent, amount = "2000" } });
        bool afterCommit = session.IsSetUp(await session.CallAsync("get_budget", new { year = session.Year }), category);
        await session.SaveCategoryFormAsync(rent);
        bool afterSave = session.IsSetUp(await session.CallAsync("get_budget", new { year = session.Year }), category);

        ItShouldStayNotSetUpAfterTheCommit();
        ItShouldBeSetUpAfterTheFormSave();

        void ItShouldStayNotSetUpAfterTheCommit() => afterCommit.ShouldBeFalse();

        void ItShouldBeSetUpAfterTheFormSave() => afterSave.ShouldBeTrue();
    }

    [Test]
    public async Task GivenAnAmountWithTooMuchPrecision_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        ToolResult result = await session.CommitAsync(1, new[] { new { lineId = rent, amount = "2200.505" } });

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("two decimal places"));
    }

    [Test]
    public async Task GivenAnEventLineAmongTheChanges_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid bonus = (await session.AddLineAsync(category, "Bonus", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;

        ToolResult result = await session.CommitAsync(1, new[] { new { lineId = rent, amount = "2000" }, new { lineId = bonus, amount = "500" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedNamingTheEventLine();
        ItShouldSaveNothingNotEvenTheOtherLine();

        void ItShouldBeRefusedNamingTheEventLine() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("Bonus"),
            r => r.Text.ShouldContain(bonus.ToString()),
            r => r.Text.ShouldContain("Nothing was saved"),
            r => r.Text.ShouldContain("Menlo app"),
            r => r.Text.ShouldNotContain("add the line again"),
            r => r.Text.ShouldContain("type can't be changed"));

        void ItShouldSaveNothingNotEvenTheOtherLine() => session.Months(plan, rent).ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task GivenTheVersionJustRead_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        string version = await session.ReadVersionAsync();

        ToolResult result = await session.CommitWithAsync(version, 1, new[] { new { lineId = rent, amount = "2000" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeMade();

        void ItShouldBeMade() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            _ => session.Months(plan, rent).ShouldAllBe(m => m == 2000m));
    }

    [Test]
    public async Task GivenAStaleVersion_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        string stale = await session.ReadVersionAsync();
        await session.CommitAsync(1, new[] { new { lineId = water, amount = "300" } });

        ToolResult result = await session.CommitWithAsync(stale, 1, new[] { new { lineId = rent, amount = "2000" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedToReadAgain();
        ItShouldSaveNothing();

        void ItShouldBeRefusedToReadAgain() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("The budget changed since you read it. Call get_budget again."));

        void ItShouldSaveNothing() => session.Months(plan, rent).ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task GivenNoVersion_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        ToolResult omitted = await session.CallAsync("commit_amounts", new { year = session.Year, fromMonth = 1, changes = new[] { new { lineId = rent, amount = "2000" } } });
        ToolResult empty = await session.CommitWithAsync("  ", 1, new[] { new { lineId = rent, amount = "2000" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefusedTheSameWay();
        ItShouldSaveNothing();

        void ItShouldBeRefusedTheSameWay() => new[] { omitted, empty }.ShouldAllBe(r => r.IsError && r.Text.Contains("The budget changed since you read it. Call get_budget again."));

        void ItShouldSaveNothing() => session.Months(plan, rent).ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task GivenTheBudgetChangedInTheAppAfterItWasRead_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        string version = await session.ReadVersionAsync();
        await session.ChangeInTheAppAsync();

        ToolResult result = await session.CommitWithAsync(version, 1, new[] { new { lineId = rent, amount = "2000" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldBeRefused();
        ItShouldSaveNothing();

        void ItShouldBeRefused() => result.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Call get_budget again."));

        void ItShouldSaveNothing() => session.Months(plan, rent).ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task GivenTheBudgetChangesBetweenTheCheckAndTheSave_WhenCommittingWithTheVersion()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();

        Result<CommitDto, BudgetError> result = await session.CommitAfterAChangeAsync(rent);

        ItShouldBeRefusedAsChanged();

        void ItShouldBeRefusedAsChanged() => result.ShouldSatisfyAllConditions(r => r.IsFailure.ShouldBeTrue(), r => r.Error.ShouldBeOfType<BudgetChangedError>());
    }

    [Test]
    public async Task GivenAnEventLineAMissingLineAndAFrozenMonth_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 3, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        Guid bonus = (await session.AddLineAsync(category, "Bonus", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;
        Guid missing = Guid.NewGuid();

        ToolResult result = await session.CommitAsync(2, new[] { new { lineId = bonus, amount = "500" }, new { lineId = missing, amount = "10" }, new { lineId = rent, amount = "2000" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        IReadOnlyList<JsonElement> refused = [.. RefusedItems(result)];

        ItShouldBeRefused();
        ItShouldListTheEventLine();
        ItShouldListTheMissingLine();
        ItShouldListTheFrozenMonthWithTheLine();
        ItShouldSaveNoneOfTheOtherLines();

        void ItShouldBeRefused() => result.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Nothing was saved"));

        void ItShouldListTheEventLine() => refused.ShouldContain(i => i.GetProperty("lineId").GetGuid() == bonus && i.GetProperty("reason").GetString()!.Contains("event"));

        void ItShouldListTheMissingLine() => refused.ShouldContain(i => i.GetProperty("lineId").GetGuid() == missing && i.GetProperty("reason").GetString()!.Contains("No such line"));

        void ItShouldListTheFrozenMonthWithTheLine() => refused.ShouldContain(i => i.GetProperty("lineId").GetGuid() == rent && i.GetProperty("month").GetInt32() == 2);

        void ItShouldSaveNoneOfTheOtherLines() => session.Months(plan, water).ShouldAllBe(m => m == 0m);
    }

    private static IEnumerable<JsonElement> RefusedItems(ToolResult result)
    {
        const string marker = "Refused as JSON: ";
        string json = result.Text[(result.Text.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];
        return JsonDocument.Parse(json).RootElement.GetProperty("refused").EnumerateArray().Select(e => e.Clone());
    }

    private static object[] Payers(Guid userId, int percent) => [new { userId, percent }];

    private static object LineArguments(int year, Guid categoryId, string name, object[] payers, object beneficiary, bool canBeCut = false, string lineType = "fixed") => new
    {
        year,
        categoryId,
        name,
        direction = "expense",
        lineType,
        payers,
        beneficiary,
        canBeCut
    };

    private sealed record ToolResult(bool IsError, string Text)
    {
        public JsonElement Json => JsonDocument.Parse(Text).RootElement;
    }

    /// <summary>One signed-in member, one budget year, and a way to call the tools as that member.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly McpBudgetFactory _factory;
        private readonly HttpClient _client;
        private readonly string _token;
        private int _id;

        private Session(McpBudgetFactory factory, User member, int year, FakeTimeProvider? clock)
        {
            _factory = factory;
            Clock = clock;
            Member = member;
            Year = year;
            _client = factory.CreateClient();
            _token = factory.Issuer.Issue(oid: member.ExternalId.Value);
        }

        public User Member { get; }

        public int Year { get; }

        /// <summary>The clock the app reads, when the session was started with a time.</summary>
        public FakeTimeProvider? Clock { get; }

        public static async Task<Session> StartAsync(PostgresApiFixture fixture, Func<int, DateTimeOffset>? now = null)
        {
            McpTestIssuer issuer = new();
            int year = TestYears.Next();
            FakeTimeProvider? clock = now is null ? null : new FakeTimeProvider(now(year));
            McpBudgetFactory factory = new(issuer, fixture.ConnectionString, clock);
            string oid = Guid.NewGuid().ToString();
            User member = await factory.AddMemberAsync(oid, "Test Member", Cancellation);
            using (IServiceScope scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<BudgetHandlers>().CreateAsync(year, Cancellation);
            }

            return new Session(factory, member, year, clock);
        }

        public async Task<ToolResult> CallAsync(string tool, object arguments)
        {
            string body = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = ++_id,
                method = "tools/call",
                @params = new { name = tool, arguments }
            });
            using HttpRequestMessage request = new(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);

            HttpResponseMessage response = await _client.SendAsync(request, Cancellation);
            string text = await response.Content.ReadAsStringAsync(Cancellation);
            string json = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("data:", StringComparison.Ordinal)) is { } data
                ? data["data:".Length..].Trim()
                : text;
            JsonElement result = JsonDocument.Parse(json).RootElement.GetProperty("result");
            bool isError = result.TryGetProperty("isError", out JsonElement flag) && flag.GetBoolean();

            return new ToolResult(isError, result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        /// <summary>Commits as Claude does: reads the budget's version with get_budget, then commits with it.</summary>
        public async Task<ToolResult> CommitAsync(int fromMonth, object changes) =>
            await CommitWithAsync(await ReadVersionAsync(), fromMonth, changes);

        public async Task<string> ReadVersionAsync() =>
            (await CallAsync("get_budget", new { year = Year })).Json.GetProperty("version").GetString()!;

        public async Task<ToolResult> CommitWithAsync(string? version, int fromMonth, object changes) =>
            await CallAsync("commit_amounts", new { year = Year, version, fromMonth, changes });

        public async Task<ToolResult> AddSeasonalAsync(object items) =>
            await CallAsync("add_seasonal_variations", new { year = Year, version = await ReadVersionAsync(), items });

        /// <summary>A line's seasonal variations in a <c>get_budget</c> result.</summary>
        public IEnumerable<JsonElement> Variations(ToolResult plan, Guid lineId) => plan.Json.GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("lines").EnumerateArray())
            .Single(l => l.GetProperty("id").GetGuid() == lineId)
            .GetProperty("seasonalVariations").EnumerateArray();

        /// <summary>Loads the budget as a save does, has the app change it, then saves the batch with the version loaded.</summary>
        public async Task<Result<IReadOnlyList<SeasonalVariationBatchResult>, BudgetError>> AddSeasonalAfterAChangeAsync(Guid lineId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            string version = context.VersionOf((await context.LoadBudgetAsync(Year, Cancellation))!);
            await ChangeInTheAppAsync();

            return await plan.AddSeasonalVariationsAsync(Year, [new SeasonalVariationBatchItem(lineId, new SeasonalVariationRequest([6], 10m, null))], version, Cancellation);
        }

        public async Task<ToolResult> RemoveAdjustmentsAsync(params Guid[] ids) =>
            await CallAsync("remove_budget_adjustments", new { year = Year, version = await ReadVersionAsync(), ids });

        public async Task<ToolResult> AddTriggeredAsync(object trigger, object items) =>
            await CallAsync("add_triggered_changes", new { year = Year, version = await ReadVersionAsync(), trigger, items });

        /// <summary>A line's triggered changes in a <c>get_budget</c> result.</summary>
        public IEnumerable<JsonElement> ConditionalChanges(ToolResult plan, Guid lineId) => plan.Json.GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("lines").EnumerateArray())
            .Single(l => l.GetProperty("id").GetGuid() == lineId)
            .GetProperty("conditionalChanges").EnumerateArray();

        /// <summary>Adds a trigger the way a member does in the app.</summary>
        public async Task<Guid> AddTriggerInTheAppAsync(string name, int month)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            BudgetTriggerHandlers triggers = scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>();
            return (await triggers.AddAsync(Year, new AddTriggerRequest(name, month), Cancellation)).Value.Id;
        }

        /// <summary>Loads the budget as a save does, has the app change it, then removes with the version loaded.</summary>
        public async Task<Result<IReadOnlyList<AdjustmentRemovalResult>, BudgetError>> RemoveAfterAChangeAsync(Guid adjustmentId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            string version = context.VersionOf((await context.LoadBudgetAsync(Year, Cancellation))!);
            await ChangeInTheAppAsync();

            return await plan.RemoveAdjustmentsAsync(Year, [adjustmentId], version, Cancellation);
        }

        /// <summary>Loads the budget as a save does, has the app change it, then saves the batch with the version loaded.</summary>
        public async Task<Result<TriggeredChangesResult, BudgetError>> AddTriggeredAfterAChangeAsync(Guid lineId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            string version = context.VersionOf((await context.LoadBudgetAsync(Year, Cancellation))!);
            await ChangeInTheAppAsync();

            return await plan.AddTriggeredChangesAsync(Year, new TriggeredChangeTrigger("New job", 9), [new TriggeredChangeBatchItem(lineId, 10m, null)], version, Cancellation);
        }

        /// <summary>Changes the budget the way a member does in the app, through a handler of its own.</summary>
        public async Task ChangeInTheAppAsync()
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            (await scope.ServiceProvider.GetRequiredService<BudgetHandlers>().AddCategoryAsync(Year, "Added in the app", null, Cancellation)).IsSuccess.ShouldBeTrue();
        }

        public async Task<AddResult> AddCategoryAsync(string name, Guid? parentId)
        {
            ToolResult result = await CallAsync("add_category", new { year = Year, name, parentId });
            result.IsError.ShouldBeFalse(result.Text);
            return new AddResult(result.Json.GetProperty("id").GetGuid(), result.Json.GetProperty("created").GetBoolean());
        }

        public async Task<AddResult> AddLineAsync(Guid categoryId, string name, object[] payers, object beneficiary, bool canBeCut = false, string lineType = "fixed")
        {
            ToolResult result = await CallAsync("add_line", LineArguments(Year, categoryId, name, payers, beneficiary, canBeCut, lineType));
            result.IsError.ShouldBeFalse(result.Text);
            return new AddResult(result.Json.GetProperty("id").GetGuid(), result.Json.GetProperty("created").GetBoolean());
        }

        /// <summary>A category with two lines, to commit amounts to.</summary>
        public async Task<(Guid Category, Guid Rent, Guid Water)> AddTwoLinesAsync()
        {
            Guid category = (await AddCategoryAsync("Home", parentId: null)).Id;
            Guid rent = (await AddLineAsync(category, "Rent", Payers(Member.Id.Value, 100), new { household = true })).Id;
            Guid water = (await AddLineAsync(category, "Water", Payers(Member.Id.Value, 100), new { household = true })).Id;
            return (category, rent, water);
        }

        /// <summary>A trigger in September and one in March, a seasonal variation on one line and a change at the September trigger on the other.</summary>
        public async Task<(Guid Later, Guid Sooner)> AddTriggersAndAdjustmentsAsync(Guid seasonalLine, Guid triggeredLine)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            BudgetTriggerHandlers triggers = scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            TriggerDto later = (await triggers.AddAsync(Year, new AddTriggerRequest("New job", 9), Cancellation)).Value;
            TriggerDto sooner = (await triggers.AddAsync(Year, new AddTriggerRequest("New school", 3), Cancellation)).Value;
            (await plan.AddSeasonalVariationAsync(Year, seasonalLine, new SeasonalVariationRequest([6, 7], 25m, null), Cancellation)).IsSuccess.ShouldBeTrue();
            (await plan.AddConditionalChangeAsync(Year, triggeredLine, new ConditionalChangeRequest(later.Id, 10m, null), Cancellation)).IsSuccess.ShouldBeTrue();
            return (later.Id, sooner.Id);
        }

        /// <summary>A line's twelve planned months in a <c>get_budget</c> result, January first.</summary>
        public decimal[] Months(ToolResult plan, Guid lineId) => [.. plan.Json.GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("lines").EnumerateArray())
            .Single(l => l.GetProperty("id").GetGuid() == lineId)
            .GetProperty("months").EnumerateArray().Select(m => m.GetDecimal())];

        public bool IsSetUp(ToolResult plan, Guid categoryId) => plan.Json.GetProperty("categories").EnumerateArray()
            .Single(c => c.GetProperty("id").GetGuid() == categoryId).GetProperty("isSetUp").GetBoolean();

        /// <summary>Commits as the budget page's form save does: through the handler's default, which marks set up.</summary>
        public async Task SaveCategoryFormAsync(Guid lineId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            Result<CommitDto, BudgetError> saved = await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>()
                .CommitAsync(Year, new CommitRequest(1, [new LineAmountDto(lineId, 2000m)]), Cancellation);
            saved.IsSuccess.ShouldBeTrue();
        }

        /// <summary>
        /// Loads the budget as a commit does, has the app change it, then saves a commit made with the version that was
        /// loaded: the change lands between the check and the save.
        /// </summary>
        public async Task<Result<CommitDto, BudgetError>> CommitAfterAChangeAsync(Guid lineId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BudgetAggregate loaded = (await context.LoadBudgetAsync(Year, Cancellation))!;
            string version = context.VersionOf(loaded);
            await ChangeInTheAppAsync();

            return await plan.CommitAsync(Year, new CommitRequest(1, [new LineAmountDto(lineId, 2000m)]), Cancellation, markSetUp: false, expectedVersion: version);
        }

        /// <summary>Sets who last modified the year's budget straight in the database, so a later change has to replace it.</summary>
        public async Task StampModifiedByAsync(Guid userId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            DbContext db = (DbContext)scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            (await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE budget.budgets SET modified_by = {userId} WHERE year = {Year}", Cancellation)).ShouldBe(1);
        }

        public async Task<Guid?> ReadBudgetModifiedByAsync()
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            return (await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == Year, Cancellation)).ModifiedBy?.Value;
        }

        public async Task<Guid?> ReadModifiedByAsync(Guid lineId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == Year, Cancellation);
            return budget.Lines.Single(l => l.Id == new LineId(lineId)).ModifiedBy?.Value;
        }

        public async Task<(LineDto Line, Guid? CreatedBy)> ReadLineAsync(Guid lineId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == Year, Cancellation);
            Line line = budget.Lines.Single(l => l.Id == new LineId(lineId));

            return (BudgetLineHandlers.ToDto(line), line.CreatedBy?.Value);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _factory.DisposeAsync();
        }
    }
}
