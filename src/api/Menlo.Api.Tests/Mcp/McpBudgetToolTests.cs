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
using ModelContextProtocol;
using ModelContextProtocol;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Mcp;

/// <summary>The budget tools through an MCP client against <c>/mcp</c>, on a real PostgreSQL database.</summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed partial class McpBudgetToolTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}";

    [Test]
    public async Task GivenABudget_WhenAddingACategoryAtTheRootAndOneUnderIt()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid root = (await session.AddCategoryAsync("Home", parentId: null)).Id;

        AddResult child = await session.AddCategoryAsync("Rent", root);
        ToolResult grandchild = await session.CallListAsync("add_categories", new[] { new { name = "Deposit", parentId = (Guid?)child.Id } });
        ToolResult tree = await session.CallAsync("list_categories", new { year = session.Year });

        ItShouldListBothInTheTree();
        ItShouldRefuseAThirdLevel();

        void ItShouldListBothInTheTree()
        {
            JsonElement top = tree.Json.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == root);
            top.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ShouldBe([child.Id]);
        }

        void ItShouldRefuseAThirdLevel() => grandchild.Items.ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("refused");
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

        AddResult first = await session.AddTagAsync(name);
        AddResult again = await session.AddTagAsync(name.ToUpperInvariant());
        ToolResult tags = await session.CallAsync("list_beneficiary_tags", new { });

        ItShouldReturnTheSameTag();
        ItShouldHaveOnlyOne();

        void ItShouldReturnTheSameTag() => again.ShouldBe(new AddResult(first.Id, Created: false));

        void ItShouldHaveOnlyOne() => tags.Json.EnumerateArray()
            .Count(t => string.Equals(t.GetProperty("name").GetString(), name, StringComparison.OrdinalIgnoreCase)).ShouldBe(1);
    }

    [Test]
    public async Task GivenALowestLevelCategory_WhenAddingALine()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid category = (await session.AddCategoryAsync("Kids", parentId: null)).Id;
        Guid tag = (await session.AddTagAsync(Unique("Child"))).Id;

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

        AddResult again = await session.AddLineAsync(category, " rent ", Payers(session.Member.Id.Value, 100), new { household = true }, canBeCut: true);
        (LineDto dto, _) = await session.ReadLineAsync(first.Id);

        ItShouldReturnTheSameLineAsIs();

        void ItShouldReturnTheSameLineAsIs() => again.ShouldSatisfyAllConditions(
            a => a.ShouldBe(new AddResult(first.Id, Created: false)),
            _ => dto.CanBeCut.ShouldBeFalse());
    }

    [Test]
    public async Task GivenLinesThatCantBeAdded_WhenAddingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid parent = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        await session.AddCategoryAsync("Rent", parent);
        Guid leaf = (await session.AddCategoryAsync("Water", parentId: null)).Id;
        string before = await session.ReadVersionAsync();

        ToolResult result = await session.CallListAsync("add_lines", new[]
        {
            LineItem(leaf, "A", Payers(Guid.NewGuid(), 100), new { household = true }),
            LineItem(leaf, "B", Payers(session.Member.Id.Value, 90), new { household = true }),
            LineItem(parent, "C", Payers(session.Member.Id.Value, 100), new { household = true }),
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseEachWithItsReason();
        ItShouldSaveNothingAndKeepTheVersion();

        void ItShouldRefuseEachWithItsReason() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldAllBe(status => status == "refused"),
            r => r.Items.Select(i => i.GetProperty("position").GetInt32()).ShouldBe([0, 1, 2]),
            r => r.Items.ShouldAllBe(i => i.GetProperty("code").GetString()!.StartsWith("Budget.", StringComparison.Ordinal) && i.GetProperty("reason").GetString()!.Length > 0),
            r => r.Json.GetProperty("accepted").GetInt32().ShouldBe(0),
            r => r.Json.GetProperty("refused").GetInt32().ShouldBe(3));

        void ItShouldSaveNothingAndKeepTheVersion() => result.ShouldSatisfyAllConditions(
            r => plan.Json.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("lines").EnumerateArray()).ShouldBeEmpty(),
            r => r.Json.GetProperty("version").GetString().ShouldBe(before));
    }

    [Test]
    public async Task GivenValidAndInvalidLines_WhenAddingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid category = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid member = session.Member.Id.Value;

        ToolResult result = await session.CallListAsync("add_lines", new[]
        {
            LineItem(category, "Rent", Payers(member, 100), new { household = true }),
            LineItem(category, "Broken", Payers(member, 90), new { household = true }),
            LineItem(category, "Water", Payers(member, 100), new { household = true }),
            LineItem(category, "rent ", Payers(member, 100), new { household = true }),
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        string nextVersion = await session.ReadVersionAsync();
        string[] names = [.. plan.Json.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("lines").EnumerateArray()).Select(l => l.GetProperty("name").GetString()!)];

        ItShouldSaveTheValidOnesAndRefuseTheInvalidOneWithItsPosition();
        ItShouldAnswerAnExistingNameWithTheEarlierLine();
        ItShouldAnswerTheVersionTheNextCallAccepts();

        void ItShouldSaveTheValidOnesAndRefuseTheInvalidOneWithItsPosition()
        {
            result.IsError.ShouldBeFalse(result.Text);
            result.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "ok", "ok"]);
            result.Items[1].GetProperty("position").GetInt32().ShouldBe(1);
            result.Items[1].GetProperty("name").GetString().ShouldBe("Broken");
            result.Items[1].GetProperty("reason").GetString().ShouldNotBeNullOrWhiteSpace();
            names.ShouldBe(["Rent", "Water"], ignoreOrder: true);
        }

        void ItShouldAnswerAnExistingNameWithTheEarlierLine()
        {
            result.Items[3].GetProperty("id").GetGuid().ShouldBe(result.Items[0].GetProperty("id").GetGuid());
            result.Items[3].GetProperty("created").GetBoolean().ShouldBeFalse();
        }

        void ItShouldAnswerTheVersionTheNextCallAccepts() => result.Json.GetProperty("version").GetString().ShouldBe(nextVersion);
    }

    [Test]
    public async Task GivenMembersAndAnUnknownYear_WhenCallingTheTools()
    {
        await using Session session = await Session.StartAsync(fixture);

        ToolResult members = await session.CallAsync("list_members", new { });
        ToolResult noYear = await session.CallAsync("list_categories", new { year = TestYears.LastBudgetYear + 1 });
        ToolResult noYearAdd = await session.CallAsync("add_categories", new { year = TestYears.Next(), version = "1", items = new[] { new { name = "X" } } });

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

        void ItShouldAnswerWithTheRecalculatedMonths() => january.Items.ShouldSatisfyAllConditions(
            items => items.Select(l => l.GetProperty("id").GetGuid()).ShouldBe([rent, water]),
            items => items[0].GetProperty("months").GetArrayLength().ShouldBe(12));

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
            JsonElement item = added.Items.ShouldHaveSingleItem();
            item.GetProperty("status").GetString().ShouldBe("ok");
            item.GetProperty("id").GetGuid().ShouldNotBe(Guid.Empty);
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
            a => a.Items[0].GetProperty("created").GetBoolean().ShouldBeFalse(),
            a => a.Items[0].GetProperty("id").GetGuid().ShouldBe(first.Items[0].GetProperty("id").GetGuid()),
            a => a.Items[0].GetProperty("months")[0].GetProperty("planned").GetDecimal().ShouldBe(1200m));

        void ItShouldAddTheDifferentRateAndStackIt() => different.ShouldSatisfyAllConditions(
            d => d.IsError.ShouldBeFalse(d.Text),
            d => d.Items[0].GetProperty("created").GetBoolean().ShouldBeTrue(),
            d => session.Variations(plan, rent).Count().ShouldBe(2),
            _ => session.Months(plan, rent)[0].ShouldBe(1250m),
            _ => session.Months(plan, rent)[11].ShouldBe(1250m),
            _ => session.Months(plan, rent)[5].ShouldBe(1000m));
    }

    [Test]
    public async Task GivenAListWithAnEventLineAPercentageBelowMinus100AndAnUnknownLine_WhenAddingSeasonalVariations()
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

        ItShouldAnswerEachItemInOrder();
        ItShouldGiveEachRefusedItemItsLineAndReason();
        ItShouldSaveOnlyTheValidOne();

        void ItShouldAnswerEachItemInOrder() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused"]),
            r => r.Items.Select(i => i.GetProperty("position").GetInt32()).ShouldBe([0, 1, 2, 3]));

        void ItShouldGiveEachRefusedItemItsLineAndReason() => result.ShouldSatisfyAllConditions(
            r => r.Items[1].GetProperty("id").GetGuid().ShouldBe(bonus),
            r => r.Items[1].GetProperty("reason").GetString().ShouldContain("event line"),
            r => r.Items[2].GetProperty("id").GetGuid().ShouldBe(rent),
            r => r.Items[2].GetProperty("reason").GetString().ShouldContain("below -100"),
            r => r.Items[3].GetProperty("id").GetGuid().ShouldBe(unknown),
            r => r.Items[3].GetProperty("reason").GetString().ShouldContain("No such line"));

        void ItShouldSaveOnlyTheValidOne() => session.ShouldSatisfyAllConditions(
            s => s.Variations(plan, rent).ShouldHaveSingleItem(),
            s => s.Months(plan, rent)[5].ShouldBe(1100m),
            s => s.Months(plan, rent)[6].ShouldBe(1000m));
    }

    [Test]
    public async Task GivenItemsThatBreakTheRules_WhenAddingSeasonalVariations()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        string before = await session.ReadVersionAsync();

        ToolResult result = await session.AddSeasonalAsync(new[]
        {
            new { lineId = rent, months = new[] { 6 }, percent = (decimal?)10m, amount = (string?)"100" },
            new { lineId = rent, months = new[] { 6 }, percent = (decimal?)null, amount = (string?)null },
            new { lineId = rent, months = Array.Empty<int>(), percent = (decimal?)10m, amount = (string?)null },
            new { lineId = rent, months = new[] { 6, 6 }, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = rent, months = new[] { 13 }, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = rent, months = new[] { 6 }, percent = (decimal?)null, amount = (string?)"1.234" },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseEachOneWithItsPosition();
        ItShouldSaveNothing();

        void ItShouldRefuseEachOneWithItsPosition() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldAllBe(status => status == "refused"),
            r => r.Items.Select(i => i.GetProperty("position").GetInt32()).ShouldBe([0, 1, 2, 3, 4, 5]),
            r => r.Items.ShouldAllBe(i => i.GetProperty("id").GetGuid() == rent),
            r => r.Items[5].GetProperty("reason").GetString().ShouldContain("two decimal places"));

        void ItShouldSaveNothing() => result.ShouldSatisfyAllConditions(
            _ => session.Variations(plan, rent).ShouldBeEmpty(),
            r => r.Json.GetProperty("version").GetString().ShouldBe(before));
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
            p => p.Items.ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("refused"),
            p => p.Items[0].GetProperty("reason").GetString().ShouldContain("before the current month"));

        void ItShouldApplyToTheOpenMonthsOnly() => partlyPast.ShouldSatisfyAllConditions(
            p => p.IsError.ShouldBeFalse(p.Text),
            p => p.Items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("month").GetInt32()).ShouldBe([6, 7, 8, 9, 10, 11, 12]),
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
    public async Task GivenTriggers_WhenAddingThemAndListingThem()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));

        ToolResult added = await session.CallListAsync("add_triggers", new object[]
        {
            new { name = "  New job ", expectedMonth = 9 },
            new { name = "new JOB", expectedMonth = 9 },
            new { name = "New job", expectedMonth = 10 },
            new { name = "  ", expectedMonth = 3 },
            new { name = "School fees", expectedMonth = 13 },
            new { name = "Loan paid off", expectedMonth = 3 },
        });
        ToolResult listed = await session.CallAsync("list_triggers", new { year = session.Year });
        ToolResult noBudget = await session.CallAsync("list_triggers", new { year = session.Year + 500 });
        Guid job = added.Items[0].GetProperty("id").GetGuid();

        ItShouldAddTheValidTriggersAndRefuseTheOthers();
        ItShouldReturnAnExistingTriggerOfTheSameMonthWithoutAddingItAgain();
        ItShouldNameTheExistingTriggerWhenTheMonthDiffers();
        ItShouldListTheTriggersEarliestMonthFirst();
        ItShouldRefuseAYearWithNoBudget();

        void ItShouldAddTheValidTriggersAndRefuseTheOthers() => added.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "refused", "refused", "refused", "ok"]),
            r => r.Items[0].GetProperty("name").GetString().ShouldBe("New job"),
            r => r.Items[0].GetProperty("created").GetBoolean().ShouldBeTrue(),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.InvalidTriggerName"));

        void ItShouldReturnAnExistingTriggerOfTheSameMonthWithoutAddingItAgain() => added.Items[1].ShouldSatisfyAllConditions(
            i => i.GetProperty("id").GetGuid().ShouldBe(job),
            i => i.GetProperty("created").GetBoolean().ShouldBeFalse());

        void ItShouldNameTheExistingTriggerWhenTheMonthDiffers() => added.Items[2].GetProperty("reason").GetString().ShouldSatisfyAllConditions(
            t => t.ShouldContain("'New job'"),
            t => t.ShouldContain("month 9"));

        void ItShouldListTheTriggersEarliestMonthFirst() => listed.Json.EnumerateArray().Select(t => (t.GetProperty("name").GetString(), t.GetProperty("expectedMonth").GetInt32(), t.GetProperty("state").GetString()))
            .ShouldBe([("Loan paid off", 3, "Expected"), ("New job", 9, "Expected")]);

        void ItShouldRefuseAYearWithNoBudget() => noBudget.IsError.ShouldBeTrue();
    }

    [Test]
    public async Task GivenTriggers_WhenChangingRealizingAndRemovingThem()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        ToolResult added = await session.CallListAsync("add_triggers", new object[] { new { name = "New job", expectedMonth = 9 }, new { name = "Bonus", expectedMonth = 3 }, new { name = "Loan", expectedMonth = 5 } });
        Guid job = added.Items[0].GetProperty("id").GetGuid();
        Guid bonus = added.Items[1].GetProperty("id").GetGuid();
        Guid loan = added.Items[2].GetProperty("id").GetGuid();
        (await session.CallListAsync("add_conditional_changes", new[] { new { lineId = rent, triggerId = job, percent = (decimal?)10m, amount = (string?)null } })).IsError.ShouldBeFalse();

        ToolResult changed = await session.CallListAsync("change_triggers", new object[]
        {
            new { triggerId = job, name = "Better job", expectedMonth = 7 },
            new { triggerId = job, name = "Again" },
            new { triggerId = bonus },
            new { triggerId = Guid.NewGuid(), name = "Nowhere" },
            new { triggerId = loan, expectedMonth = 13 },
            new { triggerId = loan, name = "Loan paid off" },
        });
        ToolResult realized = await session.CallListAsync("realize_triggers", new[] { bonus, Guid.NewGuid(), bonus });
        ToolResult removed = await session.CallListAsync("remove_triggers", new[] { job, loan, loan, Guid.NewGuid() });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);

        ItShouldRenameAndMoveAndRefuseWhatTheHandlerRefuses();
        ItShouldRecalculateTheLinesThatFollowAMovedTrigger();
        ItShouldRealizeATriggerAndRefuseAnUnknownOne();
        ItShouldRemoveATriggerNothingFollowsAndRefuseTheRest();
        ItShouldListTheTriggersThatAreLeft();

        void ItShouldRenameAndMoveAndRefuseWhatTheHandlerRefuses() => changed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused", "refused", "refused"]),
            r => r.Items[0].GetProperty("name").GetString().ShouldBe("Better job"),
            r => r.Items[1].GetProperty("reason").GetString().ShouldContain("more than once"),
            r => r.Items[2].GetProperty("reason").GetString().ShouldContain("Nothing to change"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.TriggerNotFound"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.InvalidMonth"));

        void ItShouldRecalculateTheLinesThatFollowAMovedTrigger() => session.Months(plan, rent).ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m]);

        void ItShouldRealizeATriggerAndRefuseAnUnknownOne() => realized.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "ok"]),
            r => plan.Json.GetProperty("triggers").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == bonus).GetProperty("state").GetString().ShouldBe("Realized"));

        void ItShouldRemoveATriggerNothingFollowsAndRefuseTheRest() => removed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["refused", "ok", "refused", "refused"]),
            r => r.Items[0].GetProperty("code").GetString().ShouldBe("Budget.TriggerHasEffects"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.TriggerNotFound"),
            _ => modifiedBy.ShouldBe(session.Member.Id.Value));

        void ItShouldListTheTriggersThatAreLeft() => plan.Json.GetProperty("triggers").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ShouldBe(["Bonus", "Better job"]);
    }

    [Test]
    public async Task GivenATriggerAndLines_WhenAddingAndRemovingConditionalChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        Guid bonus = (await session.AddLineAsync(category, "Bonus", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "300" } })).IsError.ShouldBeFalse();
        Guid job = OnlyId(await session.CallListAsync("add_triggers", new[] { new { name = "New job", expectedMonth = 9 } }));

        ToolResult added = await session.CallListAsync("add_conditional_changes", new object[]
        {
            new { lineId = rent, triggerId = job, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = water, triggerId = job, percent = (decimal?)null, amount = (string?)"-50.00" },
            new { lineId = rent, triggerId = job, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = bonus, triggerId = job, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = rent, triggerId = job, percent = (decimal?)-101m, amount = (string?)null },
            new { lineId = rent, triggerId = Guid.NewGuid(), percent = (decimal?)5m, amount = (string?)null },
            new { lineId = Guid.NewGuid(), triggerId = job, percent = (decimal?)5m, amount = (string?)null },
            new { lineId = water, triggerId = job, percent = (decimal?)null, amount = (string?)"1.234" },
            new { lineId = water, triggerId = job, percent = (decimal?)null, amount = (string?)null },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);
        Guid rentChange = added.Items[0].GetProperty("id").GetGuid();
        Guid waterChange = added.Items[1].GetProperty("id").GetGuid();
        ToolResult removed = await session.CallListAsync("remove_conditional_changes", new[] { rentChange, Guid.NewGuid(), rentChange });
        ToolResult afterwards = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldAnswerEachItemInOrder();
        ItShouldChangeEachLineFromTheTriggersMonthAsTheRecordedMember();
        ItShouldSkipARepeatedChange();
        ItShouldRefuseWhatTheHandlerRefuses();
        ItShouldRemoveAChangeByIdAndRefuseTheRest();

        void ItShouldAnswerEachItemInOrder() => added.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "ok", "refused", "refused", "refused", "refused", "refused", "refused"]),
            r => r.Items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal())
                .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m]));

        void ItShouldChangeEachLineFromTheTriggersMonthAsTheRecordedMember() => session.ShouldSatisfyAllConditions(
            s => s.Months(plan, rent)[8].ShouldBe(1100m),
            s => s.Months(plan, water)[8].ShouldBe(250m),
            _ => modifiedBy.ShouldBe(session.Member.Id.Value));

        void ItShouldSkipARepeatedChange() => added.Items[2].ShouldSatisfyAllConditions(
            i => i.GetProperty("id").GetGuid().ShouldBe(rentChange),
            i => i.GetProperty("created").GetBoolean().ShouldBeFalse());

        void ItShouldRefuseWhatTheHandlerRefuses() => added.ShouldSatisfyAllConditions(
            r => r.Items[3].GetProperty("reason").GetString().ShouldContain("event line"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.InvalidConditionalChange"),
            r => r.Items[5].GetProperty("code").GetString().ShouldBe("Budget.TriggerNotFound"),
            r => r.Items[6].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"),
            r => r.Items[7].GetProperty("reason").GetString().ShouldContain("decimal places"),
            r => r.Items[8].GetProperty("code").GetString().ShouldBe("Budget.InvalidConditionalChange"));

        void ItShouldRemoveAChangeByIdAndRefuseTheRest() => removed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused"]),
            r => r.Items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal()).ShouldAllBe(p => p == 1000m),
            _ => session.Months(afterwards, rent).ShouldAllBe(m => m == 1000m),
            _ => session.Months(afterwards, water)[8].ShouldBe(250m),
            _ => session.ConditionalChanges(afterwards, water).Single().GetProperty("id").GetGuid().ShouldBe(waterChange));
    }

    [Test]
    public async Task GivenAnEventLineAndAFixedLine_WhenSettingAndRemovingEventAmounts()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 3, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid service = (await session.AddLineAsync(category, "Car service", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;

        ToolResult set = await session.CallListAsync("set_event_amounts", new object[]
        {
            new { lineId = service, month = 9, amount = "2400.00" },
            new { lineId = service, month = 5, amount = "500" },
            new { lineId = service, month = 9, amount = "2600.00" },
            new { lineId = service, month = 2, amount = "100" },
            new { lineId = rent, month = 9, amount = "100" },
            new { lineId = service, month = 13, amount = "100" },
            new { lineId = service, month = 10, amount = "-1" },
            new { lineId = service, month = 10, amount = "ten" },
            new { lineId = Guid.NewGuid(), month = 10, amount = "10" },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(service);
        ToolResult removed = await session.CallListAsync("remove_event_amounts", new object[]
        {
            new { lineId = service, month = 5 },
            new { lineId = service, month = 5 },
            new { lineId = service, month = 2 },
            new { lineId = rent, month = 9 },
        });
        ToolResult afterwards = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldSetTheAmountsAndAnswerWhatTheLineNowHas();
        ItShouldRefuseWhatTheHandlerRefuses();
        ItShouldRecordTheSignedInMember();
        ItShouldRemoveAnAmountAndRefuseTheRest();

        void ItShouldSetTheAmountsAndAnswerWhatTheLineNowHas() => set.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "ok", "refused", "refused", "refused", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal()).ShouldBe([0m, 0m, 500m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]),
            _ => session.Months(plan, service).ShouldBe([0m, 0m, 0m, 0m, 500m, 0m, 0m, 0m, 2600m, 0m, 0m, 0m]));

        void ItShouldRefuseWhatTheHandlerRefuses() => set.ShouldSatisfyAllConditions(
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.EventAmountMonthFrozen"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.NotAnEventLine"),
            r => r.Items[5].GetProperty("code").GetString().ShouldBe("Budget.InvalidMonth"),
            r => r.Items[6].GetProperty("reason").GetString().ShouldContain("isn't an amount"),
            r => r.Items[7].GetProperty("reason").GetString().ShouldContain("isn't an amount"),
            r => r.Items[8].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"));

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(session.Member.Id.Value);

        void ItShouldRemoveAnAmountAndRefuseTheRest() => removed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.EventAmountNotFound"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.EventAmountMonthFrozen"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.NotAnEventLine"),
            _ => session.Months(afterwards, service).ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2600m, 0m, 0m, 0m]));
    }

    [Test]
    public async Task GivenALine_WhenAddingAndRemovingYearlyChanges()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 4, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        Guid bonus = (await session.AddLineAsync(category, "Bonus", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;
        (await session.CommitAsync(4, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "300" } })).IsError.ShouldBeFalse();

        ToolResult added = await session.CallListAsync("add_yearly_changes", new object[]
        {
            new { lineId = rent, fromMonth = 7, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = water, fromMonth = 6, percent = (decimal?)null, amount = (string?)"-50.00" },
            new { lineId = rent, fromMonth = 2, percent = (decimal?)10m, amount = (string?)null },
            new { lineId = rent, fromMonth = 8, percent = (decimal?)-101m, amount = (string?)null },
            new { lineId = rent, fromMonth = 8, percent = (decimal?)null, amount = (string?)null },
            new { lineId = rent, fromMonth = 8, percent = (decimal?)5m, amount = (string?)"5.00" },
            new { lineId = rent, fromMonth = 8, percent = (decimal?)null, amount = (string?)"abc" },
            new { lineId = Guid.NewGuid(), fromMonth = 8, percent = (decimal?)5m, amount = (string?)null },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);
        Guid rentChange = added.Items[0].GetProperty("id").GetGuid();
        ToolResult removed = await session.CallListAsync("remove_yearly_changes", new[] { rentChange, Guid.NewGuid(), rentChange });
        ToolResult afterwards = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldAddTheValidChangesAndAnswerWhatTheLineNowHas();
        ItShouldRefuseWhatTheHandlerRefuses();
        ItShouldRemoveAChangeByIdAndRefuseTheRest();

        void ItShouldAddTheValidChangesAndAnswerWhatTheLineNowHas() => added.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "refused", "refused", "refused", "refused", "refused", "refused"]),
            r => r.Items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal()).ShouldBe([1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m]),
            _ => session.Months(plan, water).Skip(3).ShouldBe([300m, 300m, 250m, 250m, 250m, 250m, 250m, 250m, 250m]),
            _ => modifiedBy.ShouldBe(session.Member.Id.Value));

        void ItShouldRefuseWhatTheHandlerRefuses() => added.ShouldSatisfyAllConditions(
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.YearlyChangeMonthFrozen"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.InvalidYearlyChange"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.InvalidYearlyChange"),
            r => r.Items[5].GetProperty("code").GetString().ShouldBe("Budget.InvalidYearlyChange"),
            r => r.Items[6].GetProperty("reason").GetString().ShouldContain("isn't an amount"),
            r => r.Items[7].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"));

        void ItShouldRemoveAChangeByIdAndRefuseTheRest() => removed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused"]),
            _ => session.Months(afterwards, rent).Skip(3).ShouldAllBe(m => m == 1000m),
            _ => session.Months(afterwards, water)[8].ShouldBe(250m));
    }

    [Test]
    public async Task GivenSeasonalVariationsAndTheYearIsUnderWay_WhenRemovingThem()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 2, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(2, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "300" } })).IsError.ShouldBeFalse();
        ToolResult added = await session.AddSeasonalAsync(new[]
        {
            new { lineId = rent, months = new[] { 2, 3, 6, 7 }, percent = (decimal?)50m, amount = (string?)null },
            new { lineId = water, months = new[] { 12 }, percent = (decimal?)10m, amount = (string?)null },
        });
        Guid variation = added.Items[0].GetProperty("id").GetGuid();
        Guid other = added.Items[1].GetProperty("id").GetGuid();
        session.Clock!.SetUtcNow(new DateTimeOffset(session.Year, 4, 10, 8, 0, 0, TimeSpan.Zero));
        Guid someoneElse = Guid.NewGuid();
        await session.StampModifiedByAsync(someoneElse);

        ToolResult removed = await session.CallListAsync("remove_seasonal_variations", new[] { variation, Guid.NewGuid(), variation });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadBudgetModifiedByAsync();

        ItShouldAnswerWithWhatTheLineNowHasFromTheCurrentMonth();
        ItShouldPutTheOpenMonthsBackAndKeepThePastOnes();
        ItShouldRefuseAnUnknownIdAndARepeatedOne();
        ItShouldLeaveOtherVariationsAlone();
        ItShouldRecordTheSignedInMember();

        void ItShouldAnswerWithWhatTheLineNowHasFromTheCurrentMonth() => removed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items[0].GetProperty("id").GetGuid().ShouldBe(variation),
            r => r.Items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("month").GetInt32()).ShouldBe([4, 5, 6, 7, 8, 9, 10, 11, 12]),
            r => r.Items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal()).ShouldAllBe(p => p == 1000m));

        void ItShouldPutTheOpenMonthsBackAndKeepThePastOnes() => session.Months(plan, rent).ShouldBe([0m, 1500m, 1500m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldRefuseAnUnknownIdAndARepeatedOne() => removed.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused"]);

        void ItShouldLeaveOtherVariationsAlone() => session.Variations(plan, water).Single().GetProperty("id").GetGuid().ShouldBe(other);

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(session.Member.Id.Value);
    }

    [Test]
    public async Task GivenALine_WhenSettingAndRemovingOverrides()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 3, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        (await session.CommitAsync(3, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "300" } })).IsError.ShouldBeFalse();

        ToolResult set = await session.CallListAsync("set_overrides", new object[]
        {
            new { lineId = rent, month = 6, amount = "1800.00" },
            new { lineId = rent, month = 2, amount = "1" },
            new { lineId = rent, month = 13, amount = "1" },
            new { lineId = rent, month = 7, amount = "-5" },
            new { lineId = rent, month = 7, amount = "1.005" },
            new { lineId = Guid.NewGuid(), month = 7, amount = "5" },
            new { lineId = water, month = 6, amount = "0" },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);
        ToolResult removed = await session.CallListAsync("remove_overrides", new object[]
        {
            new { lineId = rent, month = 6 },
            new { lineId = rent, month = 6 },
            new { lineId = rent, month = 2 },
            new { lineId = rent, month = 0 },
        });
        ToolResult afterwards = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldSetTheOverridesAndAnswerWhatTheLineNowHas();
        ItShouldRefuseWhatTheHandlerRefuses();
        ItShouldRemoveAnOverrideAndRefuseTheRest();

        void ItShouldSetTheOverridesAndAnswerWhatTheLineNowHas() => set.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused", "refused", "refused", "ok"]),
            r => r.Items[0].GetProperty("months").EnumerateArray().Select(m => m.GetProperty("planned").GetDecimal()).ShouldBe([1000m, 1000m, 1000m, 1800m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m]),
            _ => session.Months(plan, rent)[5].ShouldBe(1800m),
            _ => session.Months(plan, water)[5].ShouldBe(0m),
            _ => modifiedBy.ShouldBe(session.Member.Id.Value));

        void ItShouldRefuseWhatTheHandlerRefuses() => set.ShouldSatisfyAllConditions(
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.OverrideMonthFrozen"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.InvalidMonth"),
            r => r.Items[3].GetProperty("reason").GetString().ShouldContain("isn't an amount"),
            r => r.Items[4].GetProperty("reason").GetString().ShouldContain("decimal places"),
            r => r.Items[5].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"));

        void ItShouldRemoveAnOverrideAndRefuseTheRest() => removed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.OverrideNotFound"),
            _ => session.Months(afterwards, rent).Skip(2).ShouldAllBe(m => m == 1000m));
    }

    [Test]
    public async Task GivenAStaleOrMissingVersion_WhenCallingTheTriggerAndChangeTools()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid service = (await session.AddLineAsync(category, "Car service", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;
        (await session.CommitAsync(1, new[] { new { lineId = rent, amount = "1000" } })).IsError.ShouldBeFalse();
        Guid job = OnlyId(await session.CallListAsync("add_triggers", new[] { new { name = "New job", expectedMonth = 9 } }));
        string stale = await session.ReadVersionAsync();
        (await session.CallListAsync("add_triggers", new[] { new { name = "Other", expectedMonth = 10 } })).IsError.ShouldBeFalse();

        (string Tool, object Items)[] calls =
        [
            ("add_triggers", new[] { new { name = "Late", expectedMonth = 11 } }),
            ("change_triggers", new[] { new { triggerId = job, name = "Late" } }),
            ("realize_triggers", new[] { job }),
            ("remove_triggers", new[] { job }),
            ("add_conditional_changes", new[] { new { lineId = rent, triggerId = job, percent = 10m } }),
            ("remove_conditional_changes", new[] { Guid.NewGuid() }),
            ("set_event_amounts", new[] { new { lineId = service, month = 9, amount = "100" } }),
            ("remove_event_amounts", new[] { new { lineId = service, month = 9 } }),
            ("add_yearly_changes", new[] { new { lineId = rent, fromMonth = 8, percent = 10m } }),
            ("remove_yearly_changes", new[] { Guid.NewGuid() }),
            ("remove_seasonal_variations", new[] { Guid.NewGuid() }),
            ("set_overrides", new[] { new { lineId = rent, month = 8, amount = "100" } }),
            ("remove_overrides", new[] { new { lineId = rent, month = 8 } }),
        ];
        List<ToolResult> refusedStale = [];
        List<ToolResult> refusedMissing = [];
        foreach ((string tool, object items) in calls)
        {
            refusedStale.Add(await session.CallAsync(tool, new { year = session.Year, version = stale, items }));
            refusedMissing.Add(await session.CallAsync(tool, new { year = session.Year, items }));
        }

        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseEveryCallAndSaveNothing();

        void ItShouldRefuseEveryCallAndSaveNothing() => session.ShouldSatisfyAllConditions(
            _ => refusedStale.Concat(refusedMissing).ShouldAllBe(r => r.IsError && r.Text.Contains("The budget changed since you read it. Call get_budget again.")),
            _ => plan.Json.GetProperty("triggers").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ShouldBe(["New job", "Other"]),
            s => s.Months(plan, rent).ShouldAllBe(m => m == 1000m));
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

        void ItShouldBeRefusedWithTheReason() => february.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("refused"),
            r => r.Items[0].GetProperty("code").GetString().ShouldBe("Budget.CommitMonthFrozen"),
            r => r.Items[0].GetProperty("reason").GetString().ShouldContain("before the current month"));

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

        void ItShouldBeRefused() => result.ShouldSatisfyAllConditions(
            r => r.Items.ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("refused"),
            r => r.Items[0].GetProperty("reason").GetString().ShouldContain("two decimal places"));
    }

    [Test]
    public async Task GivenAnEventLineAmongTheItems_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (Guid category, Guid rent, _) = await session.AddTwoLinesAsync();
        Guid bonus = (await session.AddLineAsync(category, "Bonus", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;

        ToolResult result = await session.CommitAsync(1, new[] { new { lineId = rent, amount = "2000" }, new { lineId = bonus, amount = "500" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseTheEventLineNamingIt();
        ItShouldSaveTheOtherLine();

        void ItShouldRefuseTheEventLineNamingIt() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused"]),
            r => r.Items[1].GetProperty("id").GetGuid().ShouldBe(bonus),
            r => r.Items[1].GetProperty("name").GetString().ShouldBe("Bonus"),
            r => r.Items[1].GetProperty("reason").GetString().ShouldContain("set_event_amounts"),
            r => r.Items[1].GetProperty("reason").GetString().ShouldNotContain("add the line again"));

        void ItShouldSaveTheOtherLine() => session.Months(plan, rent).ShouldAllBe(m => m == 2000m);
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

        ToolResult omitted = await session.CallAsync("commit_amounts", new { year = session.Year, fromMonth = 1, items = new[] { new { lineId = rent, amount = "2000" } } });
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
    public async Task GivenTheBudgetChangesBetweenTheCheckAndTheSave_WhenRunningAList()
    {
        await using Session session = await Session.StartAsync(fixture);

        McpException? refused = await session.RunAListAfterAChangeAsync();

        ItShouldBeRefusedAsChanged();

        void ItShouldBeRefusedAsChanged() => refused.ShouldNotBeNull().Message.ShouldContain("The budget changed since you read it. Call get_budget again.");
    }

    [Test]
    public async Task GivenABudget_WhenDeletingItAndCreatingTheYearAgainAndAgain()
    {
        await using Session session = await Session.StartAsync(fixture);
        string version = await session.ReadVersionAsync();
        await session.AddCategoryAsync("Home", parentId: null);
        string current = await session.ReadVersionAsync();

        ToolResult deleted = await session.CallAsync("delete_budget", new { year = session.Year, version = current });
        ToolResult gone = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult created = await session.CallAsync("create_budget", new { year = session.Year });
        ToolResult again = await session.CallAsync("create_budget", new { year = session.Year });
        ToolResult fresh = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldHaveChangedTheBudgetBeforeTheDelete();
        ItShouldDeleteIt();
        ItShouldCreateTheYearAgainEmpty();
        ItShouldAnswerTheVersionTheNextCallAccepts();
        ItShouldRefuseACreateForAYearThatHasABudget();

        void ItShouldHaveChangedTheBudgetBeforeTheDelete() => current.ShouldNotBe(version);

        void ItShouldDeleteIt() => deleted.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetProperty("year").GetInt32().ShouldBe(session.Year),
            r => r.Json.GetProperty("deleted").GetBoolean().ShouldBeTrue(),
            _ => gone.IsError.ShouldBeTrue());

        void ItShouldCreateTheYearAgainEmpty() => created.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetProperty("year").GetInt32().ShouldBe(session.Year),
            r => r.Json.GetProperty("id").GetGuid().ShouldNotBe(Guid.Empty),
            _ => fresh.Json.GetProperty("categories").GetArrayLength().ShouldBe(0));

        void ItShouldAnswerTheVersionTheNextCallAccepts() =>
            fresh.Json.GetProperty("version").GetString().ShouldBe(created.Json.GetProperty("version").GetString());

        void ItShouldRefuseACreateForAYearThatHasABudget() => again.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("Budget.YearTaken"));
    }

    [Test]
    public async Task GivenAStaleOrMissingVersion_WhenDeletingTheBudget()
    {
        await using Session session = await Session.StartAsync(fixture);
        string version = await session.ReadVersionAsync();
        await session.AddCategoryAsync("Home", parentId: null);

        ToolResult stale = await session.CallAsync("delete_budget", new { year = session.Year, version });
        ToolResult missing = await session.CallAsync("delete_budget", new { year = session.Year });
        ToolResult noYear = await session.CallAsync("delete_budget", new { year = TestYears.Next(), version });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseTheStaleVersion();
        ItShouldRefuseAMissingVersion();
        ItShouldSayThereIsNoBudgetForAnotherYear();
        ItShouldKeepTheBudget();

        void ItShouldRefuseTheStaleVersion() => stale.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Call get_budget again."));

        void ItShouldRefuseAMissingVersion() => missing.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Call get_budget again."));

        void ItShouldSayThereIsNoBudgetForAnotherYear() => noYear.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Budget.NotFound"));

        void ItShouldKeepTheBudget() => plan.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetProperty("categories").GetArrayLength().ShouldBe(1));
    }

    [Test]
    public async Task GivenAYearThatHasStarted_WhenDeletingTheBudget()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 2, 10, 8, 0, 0, TimeSpan.Zero));
        string version = await session.ReadVersionAsync();

        ToolResult result = await session.CallAsync("delete_budget", new { year = session.Year, version });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseWithTheReason();
        ItShouldKeepTheBudget();

        void ItShouldRefuseWithTheReason() => result.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Budget.YearStarted"));

        void ItShouldKeepTheBudget() => plan.IsError.ShouldBeFalse(plan.Text);
    }

    [Test]
    public async Task GivenTheAnswersVersion_WhenCallingAgainWithItAndWithTheOldOne()
    {
        await using Session session = await Session.StartAsync(fixture);
        string version = await session.ReadVersionAsync();

        ToolResult first = await session.CallAsync("add_categories", new { year = session.Year, version, items = new[] { new { name = "Home" } } });
        string next = first.Json.GetProperty("version").GetString()!;
        ToolResult second = await session.CallAsync("add_categories", new { year = session.Year, version = next, items = new[] { new { name = "Food" } } });
        ToolResult reused = await session.CallAsync("add_categories", new { year = session.Year, version, items = new[] { new { name = "Fun" } } });
        ToolResult tree = await session.CallAsync("list_categories", new { year = session.Year });

        ItShouldChangeTheVersionWhenSomethingWasSaved();
        ItShouldAcceptTheVersionOfTheLastAnswer();
        ItShouldRefuseTheOldVersionAndSaveNothing();

        void ItShouldChangeTheVersionWhenSomethingWasSaved() => next.ShouldNotBe(version);

        void ItShouldAcceptTheVersionOfTheLastAnswer() => second.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("ok"),
            r => r.Json.GetProperty("version").GetString().ShouldNotBe(next));

        void ItShouldRefuseTheOldVersionAndSaveNothing() => reused.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("The budget changed since you read it. Call get_budget again."),
            _ => tree.Json.EnumerateArray().Select(c => c.GetProperty("name").GetString()).ShouldBe(["Food", "Home"], ignoreOrder: true));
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
        IReadOnlyList<JsonElement> items = result.Items;

        ItShouldRefuseEveryItemInOrder();
        ItShouldGiveTheEventLineItsReason();
        ItShouldGiveTheMissingLineItsReason();
        ItShouldGiveTheFrozenMonthWithTheLine();
        ItShouldSaveNothing();

        void ItShouldRefuseEveryItemInOrder() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            _ => items.Select(i => i.GetProperty("status").GetString()).ShouldAllBe(status => status == "refused"),
            _ => items.Select(i => i.GetProperty("position").GetInt32()).ShouldBe([0, 1, 2]));

        void ItShouldGiveTheEventLineItsReason() => items[0].ShouldSatisfyAllConditions(
            i => i.GetProperty("id").GetGuid().ShouldBe(bonus),
            i => i.GetProperty("reason").GetString().ShouldContain("event"));

        void ItShouldGiveTheMissingLineItsReason() => items[1].ShouldSatisfyAllConditions(
            i => i.GetProperty("id").GetGuid().ShouldBe(missing),
            i => i.GetProperty("reason").GetString().ShouldContain("No such line"));

        void ItShouldGiveTheFrozenMonthWithTheLine() => items[2].ShouldSatisfyAllConditions(
            i => i.GetProperty("id").GetGuid().ShouldBe(rent),
            i => i.GetProperty("reason").GetString().ShouldContain("Month 2 is before the current month"));

        void ItShouldSaveNothing() => session.Months(plan, water).ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task GivenAListOfCategories_WhenAddingThemWithABlankNameAndARepeatedName()
    {
        await using Session session = await Session.StartAsync(fixture);

        ToolResult result = await session.CallListAsync("add_categories", new[] { new { name = "Home" }, new { name = "  " }, new { name = " home " } });
        ToolResult tree = await session.CallAsync("list_categories", new { year = session.Year });

        ItShouldAnswerEachItemInOrder();
        ItShouldAnswerTheRepeatedNameWithTheEarlierCategory();
        ItShouldSaveTheValidCategoryOnce();

        void ItShouldAnswerEachItemInOrder() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "ok"]),
            r => r.Items[1].GetProperty("position").GetInt32().ShouldBe(1),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.InvalidCategoryName"));

        void ItShouldAnswerTheRepeatedNameWithTheEarlierCategory() => result.ShouldSatisfyAllConditions(
            r => r.Items[2].GetProperty("id").GetGuid().ShouldBe(r.Items[0].GetProperty("id").GetGuid()),
            r => r.Items[2].GetProperty("created").GetBoolean().ShouldBeFalse());

        void ItShouldSaveTheValidCategoryOnce() => tree.Json.EnumerateArray().Select(c => c.GetProperty("name").GetString()).ShouldBe(["Home"]);
    }

    [Test]
    public async Task GivenCategories_WhenRenamingAndMovingThemAndRefusingTheRest()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid home = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid food = (await session.AddCategoryAsync("Food", parentId: null)).Id;
        Guid fun = (await session.AddCategoryAsync("Fun", home)).Id;
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.CallListAsync("change_categories", new object[]
        {
            new { categoryId = food, name = "Groceries" },
            new { categoryId = fun, toRoot = true },
            new { categoryId = unknown, name = "X" },
            new { categoryId = home },
            new { categoryId = home, name = "Groceries" },
            new { categoryId = food, parentId = home, toRoot = true },
        });
        ToolResult tree = await session.CallAsync("list_categories", new { year = session.Year });

        ItShouldAnswerEachItemInOrder();
        ItShouldGiveTheReasonsAndTheCategoryEachNames();
        ItShouldRenameAndMoveTheAcceptedOnes();

        void ItShouldAnswerEachItemInOrder() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "refused", "refused", "refused", "refused"]),
            r => r.Items.Select(i => i.GetProperty("position").GetInt32()).ShouldBe([0, 1, 2, 3, 4, 5]));

        void ItShouldGiveTheReasonsAndTheCategoryEachNames() => result.ShouldSatisfyAllConditions(
            r => r.Items[2].GetProperty("id").GetGuid().ShouldBe(unknown),
            r => r.Items[3].GetProperty("reason").GetString().ShouldContain("Nothing to change"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.CategoryNameTaken"),
            r => r.Items[5].GetProperty("reason").GetString().ShouldContain("not both"));

        void ItShouldRenameAndMoveTheAcceptedOnes() => tree.Json.EnumerateArray().ShouldSatisfyAllConditions(
            roots => roots.Select(c => c.GetProperty("name").GetString()).ShouldBe(["Fun", "Groceries", "Home"], ignoreOrder: true),
            roots => roots.Single(c => c.GetProperty("id").GetGuid() == home).GetProperty("children").GetArrayLength().ShouldBe(0));
    }

    [Test]
    public async Task GivenCategoriesOfWhichOneHasALine_WhenRemovingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid empty = (await session.AddCategoryAsync("Empty", parentId: null)).Id;
        Guid used = (await session.AddCategoryAsync("Used", parentId: null)).Id;
        await session.AddLineAsync(used, "Rent", Payers(session.Member.Id.Value, 100), new { household = true });
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.CallListAsync("remove_categories", new[] { empty, used, unknown });
        ToolResult tree = await session.CallAsync("list_categories", new { year = session.Year });

        ItShouldRemoveTheEmptyCategoryOnly();
        ItShouldGiveTheReasonOfEachRefusedOne();

        void ItShouldRemoveTheEmptyCategoryOnly() => tree.Json.EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ShouldBe([used]);

        void ItShouldGiveTheReasonOfEachRefusedOne() => result.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused"]),
            r => r.Items[1].GetProperty("id").GetGuid().ShouldBe(used),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.CategoryNotEmpty"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.CategoryNotFound"));
    }

    [Test]
    public async Task GivenTagsWithABlankNameAndARepeatedName_WhenAddingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        string name = Unique("Child");

        ToolResult result = await session.CallListAsync("add_beneficiary_tags", new[] { new { name }, new { name = " " }, new { name = name.ToUpperInvariant() } });
        ToolResult tags = await session.CallAsync("list_beneficiary_tags", new { });

        ItShouldSaveTheValidTagOnceAndRefuseTheBlankOne();
        ItShouldAnswerTheRepeatedNameWithTheEarlierTag();

        void ItShouldSaveTheValidTagOnceAndRefuseTheBlankOne() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "ok"]),
            _ => tags.Json.EnumerateArray().Count(t => string.Equals(t.GetProperty("name").GetString(), name, StringComparison.OrdinalIgnoreCase)).ShouldBe(1));

        void ItShouldAnswerTheRepeatedNameWithTheEarlierTag() => result.ShouldSatisfyAllConditions(
            r => r.Items[2].GetProperty("id").GetGuid().ShouldBe(r.Items[0].GetProperty("id").GetGuid()),
            r => r.Items[2].GetProperty("created").GetBoolean().ShouldBeFalse());
    }

    [Test]
    public async Task GivenTags_WhenRenamingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid first = (await session.AddTagAsync(Unique("Alpha"))).Id;
        Guid second = (await session.AddTagAsync(Unique("Beta"))).Id;
        string taken = (await session.CallAsync("list_beneficiary_tags", new { })).Json.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == second).GetProperty("name").GetString()!;
        string renamed = Unique("Gamma");

        ToolResult result = await session.CallListAsync("rename_beneficiary_tags", new[]
        {
            new { tagId = first, name = renamed },
            new { tagId = first, name = Unique("Delta") },
            new { tagId = Guid.NewGuid(), name = Unique("Epsilon") },
            new { tagId = second, name = renamed.ToUpperInvariant() },
        });
        ToolResult tags = await session.CallAsync("list_beneficiary_tags", new { });

        ItShouldAnswerEachItemInOrder();
        ItShouldRenameOnlyTheFirstTagOnce();

        void ItShouldAnswerEachItemInOrder() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("reason").GetString().ShouldContain("more than once"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.BeneficiaryTagNotFound"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.BeneficiaryTagNameTaken"));

        void ItShouldRenameOnlyTheFirstTagOnce() => tags.Json.EnumerateArray().ToDictionary(t => t.GetProperty("id").GetGuid(), t => t.GetProperty("name").GetString()).ShouldSatisfyAllConditions(
            names => names[first].ShouldBe(renamed),
            names => names[second].ShouldBe(taken));
    }

    [Test]
    public async Task GivenLines_WhenChangingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid home = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid food = (await session.AddCategoryAsync("Food", parentId: null)).Id;
        Guid parent = (await session.AddCategoryAsync("Parent", parentId: null)).Id;
        await session.AddCategoryAsync("Child", parent);
        Guid rent = (await session.AddLineAsync(home, "Rent", Payers(session.Member.Id.Value, 100), new { household = true })).Id;
        Guid water = (await session.AddLineAsync(home, "Water", Payers(session.Member.Id.Value, 100), new { household = true })).Id;
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = rent, name = "Rent and levies", categoryId = food, lineType = "variable", canBeCut = true },
            new { lineId = water },
            new { lineId = unknown, name = "X" },
            new { lineId = water, categoryId = parent },
        });
        (LineDto changed, _) = await session.ReadLineAsync(rent);
        (LineDto untouched, _) = await session.ReadLineAsync(water);
        Guid? modifiedBy = await session.ReadModifiedByAsync(rent);

        ItShouldAnswerEachItemInOrder();
        ItShouldChangeTheAcceptedLineAsTheHandlerDoes();
        ItShouldLeaveTheRefusedLineAlone();
        ItShouldRecordTheSignedInMember();

        void ItShouldAnswerEachItemInOrder() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused"]),
            r => r.Items[0].GetProperty("id").GetGuid().ShouldBe(rent),
            r => r.Items[1].GetProperty("reason").GetString().ShouldContain("Nothing to change"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.CategoryNotLowestLevel"));

        void ItShouldChangeTheAcceptedLineAsTheHandlerDoes() => changed.ShouldSatisfyAllConditions(
            l => l.Name.ShouldBe("Rent and levies"),
            l => l.CategoryId.ShouldBe(food),
            l => l.LineType.ShouldBe(LineType.Variable),
            l => l.CanBeCut.ShouldBeTrue());

        void ItShouldLeaveTheRefusedLineAlone() => untouched.ShouldSatisfyAllConditions(
            l => l.CategoryId.ShouldBe(home),
            l => l.Name.ShouldBe("Water"));

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(session.Member.Id.Value);
    }

    [Test]
    public async Task GivenLines_WhenRemovingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        (Guid category, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.CallListAsync("remove_lines", new[] { rent, unknown });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        Guid[] left = [.. plan.Json.GetProperty("categories").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == category).GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("id").GetGuid())];

        ItShouldRemoveTheKnownLineAndRefuseTheUnknownOne();

        void ItShouldRemoveTheKnownLineAndRefuseTheUnknownOne() => result.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused"]),
            r => r.Items[1].GetProperty("id").GetGuid().ShouldBe(unknown),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"),
            _ => left.ShouldBe([water]));
    }

    [Test]
    public async Task GivenLinesAndAnUnknownOneAndARepeatedOne_WhenCommitting()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        (_, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        Guid unknown = Guid.NewGuid();

        ToolResult result = await session.CommitAsync(1, new[]
        {
            new { lineId = rent, amount = "2000" },
            new { lineId = unknown, amount = "10" },
            new { lineId = water, amount = "abc" },
            new { lineId = rent, amount = "3000" },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldSaveTheValidItemAndRefuseTheOthersWithTheirPositions();
        ItShouldPlanTheValidAmountAndLeaveTheOtherLine();

        void ItShouldSaveTheValidItemAndRefuseTheOthersWithTheirPositions() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("id").GetGuid().ShouldBe(unknown),
            r => r.Items[2].GetProperty("id").GetGuid().ShouldBe(water),
            r => r.Items[2].GetProperty("reason").GetString().ShouldContain("isn't an amount"),
            r => r.Items[3].GetProperty("reason").GetString().ShouldContain("more than once"));

        void ItShouldPlanTheValidAmountAndLeaveTheOtherLine() => session.ShouldSatisfyAllConditions(
            s => s.Months(plan, rent).ShouldAllBe(m => m == 2000m),
            s => s.Months(plan, water).ShouldAllBe(m => m == 0m));
    }

    [Test]
    public async Task GivenAnEmptyListOrAMissingList_WhenCallingAListTool()
    {
        await using Session session = await Session.StartAsync(fixture);
        string version = await session.ReadVersionAsync();

        ToolResult empty = await session.CallAsync("add_categories", new { year = session.Year, version, items = Array.Empty<object>() });
        ToolResult missing = await session.CallAsync("add_categories", new { year = session.Year, version });

        ItShouldRefuseTheCall();

        void ItShouldRefuseTheCall() => new[] { empty, missing }.ShouldAllBe(r => r.IsError);
    }

    [Test]
    public async Task GivenPayslips_WhenAddingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid owner = session.Member.Id.Value;

        ToolResult result = await session.CallListAsync("add_payslips", new object[]
        {
            new { ownerId = owner, name = "Main job" },
            new { ownerId = owner, name = "main JOB" },
            new { ownerId = Guid.NewGuid(), name = "Side job" },
            new { ownerId = owner, name = " " },
            new { ownerId = owner, name = "Side job" },
        });
        ToolResult listed = await session.CallAsync("list_payslips", new { year = session.Year });
        Guid mainJob = result.Items[0].GetProperty("id").GetGuid();
        Guid? modifiedBy = await session.ReadModifiedByAsync(listed.Json.EnumerateArray().First().GetProperty("netPay").GetProperty("lineId").GetGuid());

        ItShouldAddTheValidPayslipsAndRefuseTheOthersWithTheirReasons();
        ItShouldListEachPayslipWithItsOwnerAndNetPayLine();
        ItShouldRecordTheSignedInMember();

        void ItShouldAddTheValidPayslipsAndRefuseTheOthersWithTheirReasons() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused", "ok"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.PayslipNameTaken"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.PayslipOwnerNotAMember"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.InvalidPayslipName"),
            r => r.Json.GetProperty("accepted").GetInt32().ShouldBe(2),
            r => r.Json.GetProperty("refused").GetInt32().ShouldBe(3));

        void ItShouldListEachPayslipWithItsOwnerAndNetPayLine() => listed.Json.EnumerateArray().ToArray().ShouldSatisfyAllConditions(
            payslips => payslips.Select(p => p.GetProperty("name").GetString()).ShouldBe(["Main job", "Side job"], ignoreOrder: true),
            payslips => payslips.ShouldAllBe(p => p.GetProperty("ownerId").GetGuid() == owner),
            payslips => payslips.Single(p => p.GetProperty("id").GetGuid() == mainJob).GetProperty("netPay").GetProperty("name").GetString().ShouldBe("Main job net pay"),
            payslips => payslips.ShouldAllBe(p => p.GetProperty("lines").GetArrayLength() == 0));

        void ItShouldRecordTheSignedInMember() => modifiedBy.ShouldBe(owner);
    }

    [Test]
    public async Task GivenPayslips_WhenRenamingAndRemovingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid owner = session.Member.Id.Value;
        ToolResult added = await session.CallListAsync("add_payslips", new[] { new { ownerId = owner, name = "Main job" }, new { ownerId = owner, name = "Side job" } });
        Guid mainJob = added.Items[0].GetProperty("id").GetGuid();
        Guid sideJob = added.Items[1].GetProperty("id").GetGuid();
        Guid unknown = Guid.NewGuid();

        ToolResult renamed = await session.CallListAsync("rename_payslips", new object[]
        {
            new { payslipId = mainJob, name = "Day job" },
            new { payslipId = mainJob, name = "Other" },
            new { payslipId = sideJob, name = "day job" },
            new { payslipId = unknown, name = "X" },
        });
        ToolResult removed = await session.CallListAsync("remove_payslips", new[] { sideJob, unknown });
        ToolResult listed = await session.CallAsync("list_payslips", new { year = session.Year });

        ItShouldRenameThePayslipAndItsNetPay();
        ItShouldRemoveTheKnownPayslipAndRefuseTheUnknownOne();

        void ItShouldRenameThePayslipAndItsNetPay() => renamed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("reason").GetString().ShouldContain("more than once"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.PayslipNameTaken"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.PayslipNotFound"),
            _ => listed.Json.EnumerateArray().Single().GetProperty("netPay").GetProperty("name").GetString().ShouldBe("Day job net pay"));

        void ItShouldRemoveTheKnownPayslipAndRefuseTheUnknownOne() => removed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.PayslipNotFound"),
            _ => listed.Json.EnumerateArray().Single().GetProperty("id").GetGuid().ShouldBe(mainJob));
    }

    [Test]
    public async Task GivenLinesAndAPayslip_WhenJoiningThemAndCommittingAmounts()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid pay = (await session.AddCategoryAsync("Pay", parentId: null)).Id;
        Guid salary = (await session.AddLineAsync(pay, "Salary", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        Guid paye = (await session.AddLineAsync(pay, "PAYE", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        Guid loose = (await session.AddLineAsync(pay, "Loose", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        ToolResult added = await session.CallListAsync("add_payslips", new[] { new { ownerId = owner, name = "Main job" } });
        Guid payslip = added.Items.Single().GetProperty("id").GetGuid();
        Guid otherPayslip = (await session.CallListAsync("add_payslips", new[] { new { ownerId = owner, name = "Side job" } }))
            .Items.Single().GetProperty("id").GetGuid();

        ToolResult joined = await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = salary, payslipId = payslip, payslipKind = "earning" },
            new { lineId = paye, payslipId = payslip, payslipKind = "tax" },
            new { lineId = loose, payslipId = payslip },
            new { lineId = loose, payslipKind = "tax" },
            new { lineId = loose, payslipId = Guid.NewGuid(), payslipKind = "earning" },
            new { lineId = salary, payslipId = otherPayslip, payslipKind = "earning" },
        });
        ToolResult listed = await session.CallAsync("list_payslips", new { year = session.Year });
        Guid netPay = listed.Json.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == payslip).GetProperty("netPay").GetProperty("lineId").GetGuid();
        ToolResult committed = await session.CommitAsync(1, new[] { new { lineId = salary, amount = "10000" }, new { lineId = paye, amount = "2500" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult removed = await session.CallListAsync("remove_payslips", new[] { payslip });

        ItShouldJoinTheLinesWithTheirKindsAndRefuseTheRest();
        ItShouldListTheLinesWithTheirKinds();
        ItShouldRecalculateTheNetPayWhenTheLinesAreCommitted();
        ItShouldRefuseToRemoveAPayslipThatHasLines();

        void ItShouldJoinTheLinesWithTheirKindsAndRefuseTheRest() => joined.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "refused", "refused", "refused", "refused"]),
            r => r.Items[2].GetProperty("reason").GetString().ShouldContain("together"),
            r => r.Items[3].GetProperty("reason").GetString().ShouldContain("together"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.PayslipNotFound"),
            r => r.Items[5].GetProperty("code").GetString().ShouldBe("Budget.PayslipLineCannotMove"),
            r => r.Items[5].GetProperty("reason").GetString().ShouldContain("add it again"));

        void ItShouldListTheLinesWithTheirKinds() => listed.Json.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == payslip).GetProperty("lines").EnumerateArray()
            .Select(l => (l.GetProperty("name").GetString(), l.GetProperty("kind").GetString()))
            .ShouldBe([("PAYE", "Tax"), ("Salary", "Earning")]);

        void ItShouldRecalculateTheNetPayWhenTheLinesAreCommitted() => committed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            _ => session.Months(plan, netPay).ShouldAllBe(m => m == 7500m));

        void ItShouldRefuseToRemoveAPayslipThatHasLines() => removed.Items.Single().GetProperty("status").GetString().ShouldBe("refused");
    }

    [Test]
    public async Task GivenATaxLineWorkedOutFromAKnownTax_WhenChangingWhatItPlans()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid pay = (await session.AddCategoryAsync("Pay", parentId: null)).Id;
        Guid salary = (await session.AddLineAsync(pay, "Salary", Payers(owner, 100), new { household = true })).Id;
        Guid paye = (await session.AddLineAsync(pay, "PAYE", Payers(owner, 100), new { household = true })).Id;
        Guid payslip = (await session.CallListAsync("add_payslips", new[] { new { ownerId = owner, name = "Main job" } }))
            .Items.Single().GetProperty("id").GetGuid();
        (await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = salary, payslipId = payslip, payslipKind = "earning" },
            new { lineId = paye, payslipId = payslip, payslipKind = "tax" },
        })).IsError.ShouldBeFalse();
        await session.SetKnownTaxAsync(payslip, new SetKnownTaxRequest(0, 15_000m, 48_500m, 40m));

        ToolResult raised = await session.CommitAsync(1, new[] { new { lineId = salary, amount = "50875" } });
        ToolResult typed = await session.CommitAsync(1, new[] { new { lineId = paye, amount = "1" } });
        ToolResult percentage = await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = paye, percentage = new { rate = 10, basePayslipId = payslip } },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        raised.IsError.ShouldBeFalse(raised.Text);
        ItShouldRefuseAndSayWhoCanChangeIt(typed);
        ItShouldRefuseAndSayWhoCanChangeIt(percentage);
        session.Months(plan, paye).ShouldAllBe(month => month == 15_950m);

        static void ItShouldRefuseAndSayWhoCanChangeIt(ToolResult refused) => refused.Items.Single().ShouldSatisfyAllConditions(
            i => i.GetProperty("status").GetString().ShouldBe("refused"),
            i => i.GetProperty("code").GetString().ShouldBe("Budget.LineFollowsKnownTax"),
            i => i.GetProperty("reason").GetString().ShouldNotBeNull().ShouldContain("A member can remove the known tax in Menlo"));
    }

    [Test]
    public async Task GivenACashLineWorkedOutFromAPackage_WhenChangingWhatItPlans()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid pay = (await session.AddCategoryAsync("Pay", parentId: null)).Id;
        Guid cash = (await session.AddLineAsync(pay, "Cash", Payers(owner, 100), new { household = true })).Id;
        Guid payslip = (await session.CallListAsync("add_payslips", new[] { new { ownerId = owner, name = "Main job" } }))
            .Items.Single().GetProperty("id").GetGuid();
        (await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = cash, payslipId = payslip, payslipKind = "earning" },
        })).IsError.ShouldBeFalse();
        await session.SetUpPackageAsync(payslip, new SetUpPackageRequest(
            new PackageLineRequest(cash),
            [new FundRequest(new PackageLineRequest(null, "Provident fund", IsTaxed: false), 5m, null)],
            new TypedPackageDto(0, 50_000m)));

        ToolResult typed = await session.CommitAsync(1, new[] { new { lineId = cash, amount = "1" } });
        ToolResult percentage = await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = cash, percentage = new { rate = 10, basePayslipId = payslip } },
        });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldRefuseAndSayWhoCanChangeIt(typed);
        ItShouldRefuseAndSayWhoCanChangeIt(percentage);
        session.Months(plan, cash).ShouldAllBe(month => month == 47_500m);

        static void ItShouldRefuseAndSayWhoCanChangeIt(ToolResult refused) => refused.Items.Single().ShouldSatisfyAllConditions(
            i => i.GetProperty("status").GetString().ShouldBe("refused"),
            i => i.GetProperty("code").GetString().ShouldBe("Budget.LineFollowsPackage"),
            i => i.GetProperty("reason").GetString().ShouldNotBeNull().ShouldContain("A member can change the package in Menlo"));
    }

    [Test]
    public async Task GivenALineThatFollowsAnotherLine_WhenChangingItsAmountOrRemovingItsBase()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid category = (await session.AddCategoryAsync("Giving", parentId: null)).Id;
        Guid income = (await session.AddLineAsync(category, "Salary", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        Guid tithe = (await session.AddLineAsync(category, "Tithe", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        (await session.CommitAsync(1, new[] { new { lineId = income, amount = "10000" } })).IsError.ShouldBeFalse();

        ToolResult followed = await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = tithe, percentage = new { rate = 10, baseLineId = income } },
        });
        ToolResult committed = await session.CommitAsync(1, new[] { new { lineId = tithe, amount = "1" } });
        ToolResult yearly = await session.CallListAsync("add_yearly_changes", new[] { new { lineId = tithe, fromMonth = 8, percent = 10m } });
        ToolResult removed = await session.CallListAsync("remove_lines", new[] { income });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldFollowTheLine();
        ItShouldRefuseToCommitToTheFollower();
        ItShouldRefuseAYearlyChangeOnTheFollower();
        ItShouldRefuseToRemoveTheBaseNamingTheFollower();

        void ItShouldFollowTheLine() => (followed.Items.Single().GetProperty("status").GetString(), session.Months(plan, tithe).All(a => a == 1000m))
            .ShouldBe(("ok", true));

        void ItShouldRefuseToCommitToTheFollower() => committed.Items.Single().ShouldSatisfyAllConditions(
            i => i.GetProperty("status").GetString().ShouldBe("refused"),
            i => i.GetProperty("reason").GetString().ShouldContain("change_lines"));

        void ItShouldRefuseAYearlyChangeOnTheFollower() => yearly.Items.Single().ShouldSatisfyAllConditions(
            i => i.GetProperty("code").GetString().ShouldBe("Budget.LineIsCalculated"),
            i => i.GetProperty("reason").GetString().ShouldContain("change_lines"));

        void ItShouldRefuseToRemoveTheBaseNamingTheFollower() => removed.Items.Single().ShouldSatisfyAllConditions(
            i => i.GetProperty("code").GetString().ShouldBe("Budget.LineHasFollowers"),
            i => i.GetProperty("reason").GetString().ShouldBe("Tithe follows Salary. Change or clear its percentage first."));
    }

    [Test]
    public async Task GivenAPayslipTaxLine_WhenSettingAPercentageOfTheGrossAndCommittingAmounts()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid pay = (await session.AddCategoryAsync("Pay", parentId: null)).Id;
        Guid salary = (await session.AddLineAsync(pay, "Salary", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        Guid paye = (await session.AddLineAsync(pay, "PAYE", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        ToolResult added = await session.CallListAsync("add_payslips", new[] { new { ownerId = owner, name = "Main job" } });
        Guid payslip = added.Items.Single().GetProperty("id").GetGuid();
        (await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = salary, payslipId = payslip, payslipKind = "earning" },
            new { lineId = paye, payslipId = payslip, payslipKind = "tax" },
        })).IsError.ShouldBeFalse();
        Guid netPay = (await session.CallAsync("list_payslips", new { year = session.Year })).Json.EnumerateArray().Single().GetProperty("netPay").GetProperty("lineId").GetGuid();
        (await session.CommitAsync(1, new[] { new { lineId = salary, amount = "10000" } })).IsError.ShouldBeFalse();

        ToolResult rated = await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = paye, percentage = new { rate = 25, basePayslipId = payslip } },
            new { lineId = salary, percentage = new { rate = 10, basePayslipId = payslip } },
            new { lineId = paye, percentage = new { rate = 101, basePayslipId = payslip } },
            new { lineId = paye, percentage = "high" },
            new { lineId = paye, percentage = new { rate = 10, baseLineId = salary, basePayslipId = payslip } },
        });
        ToolResult committed = await session.CommitAsync(1, new[] { new { lineId = paye, amount = "1" }, new { lineId = salary, amount = "12000" } });
        ToolResult plan = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult listed = await session.CallAsync("list_payslips", new { year = session.Year });
        ToolResult cleared = await session.CallListAsync("change_lines", new object?[] { new { lineId = paye, percentage = (object?)null } });
        ToolResult after = await session.CallAsync("get_budget", new { year = session.Year });

        ItShouldSetThePercentageAndRefuseTheRest();
        ItShouldRefuseToCommitToThePercentageLineButCommitTheEarning();
        ItShouldPlanTaxAndNetPayFromTheGross();
        ItShouldShowThePercentageOnThePayslipLine();
        ItShouldClearThePercentage();

        void ItShouldSetThePercentageAndRefuseTheRest() => rated.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.PercentageCycle"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.InvalidPercentage"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.InvalidPercentage"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.InvalidPercentage"));

        void ItShouldRefuseToCommitToThePercentageLineButCommitTheEarning() => committed.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["refused", "ok"]),
            r => r.Items[0].GetProperty("reason").GetString().ShouldContain("percentage line"));

        void ItShouldPlanTaxAndNetPayFromTheGross() => (session.Months(plan, paye), session.Months(plan, netPay)).ShouldSatisfyAllConditions(
            m => m.Item1.ShouldAllBe(a => a == 3000m),
            m => m.Item2.ShouldAllBe(a => a == 9000m));

        void ItShouldShowThePercentageOnThePayslipLine() => listed.Json.EnumerateArray().Single().GetProperty("lines").EnumerateArray()
            .Single(l => l.GetProperty("name").GetString() == "PAYE").GetProperty("percentage").GetProperty("rate").GetDecimal().ShouldBe(25m);

        void ItShouldClearThePercentage() => (cleared.Items.Single().GetProperty("status").GetString(), session.Months(after, paye).All(a => a == 3000m))
            .ShouldBe(("ok", true));
    }

    [Test]
    public async Task GivenRentalUnits_WhenAddingRenamingAndListingThem()
    {
        await using Session session = await Session.StartAsync(fixture);
        string cottage = Unique("Cottage");
        string flat = Unique("Flat");
        string untouched = Unique("Garage");

        ToolResult added = await session.CallListAsync("add_rental_units", new object[]
        {
            new { name = cottage },
            new { name = flat },
            new { name = cottage.ToUpperInvariant() },
            new { name = "  " },
            new { name = untouched },
        });
        Guid cottageId = added.Items[0].GetProperty("id").GetGuid();
        Guid flatId = added.Items[1].GetProperty("id").GetGuid();
        Guid garageId = added.Items[4].GetProperty("id").GetGuid();
        ToolResult again = await session.CallListAsync("add_rental_units", new[] { new { name = $" {flat} " } });
        string renamedCottage = Unique("Big cottage");
        ToolResult renamed = await session.CallListAsync("rename_rental_units", new object[]
        {
            new { rentalUnitId = cottageId, name = renamedCottage },
            new { rentalUnitId = cottageId, name = Unique("Again") },
            new { rentalUnitId = flatId, name = flat.ToUpperInvariant() },
            new { rentalUnitId = garageId, name = renamedCottage.ToLowerInvariant() },
            new { rentalUnitId = Guid.NewGuid(), name = "Nowhere" },
            new { rentalUnitId = garageId, name = (string?)null },
        });
        ToolResult listed = await session.CallAsync("list_rental_units", new { });

        ItShouldAddTheValidUnitsAndRefuseTheOthers();
        ItShouldReturnAnExistingUnitWithoutAddingItAgain();
        ItShouldRenameAndRefuseWhatTheHandlerRefuses();
        ItShouldListTheUnitsWithTheirNewNames();

        void ItShouldAddTheValidUnitsAndRefuseTheOthers() => added.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "ok", "refused", "ok"]),
            r => r.Items[2].GetProperty("id").GetGuid().ShouldBe(cottageId),
            r => r.Items[2].GetProperty("created").GetBoolean().ShouldBeFalse(),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("RentalUnit.InvalidName"));

        void ItShouldReturnAnExistingUnitWithoutAddingItAgain() => again.Items.Single().ShouldSatisfyAllConditions(
            i => i.GetProperty("id").GetGuid().ShouldBe(flatId),
            i => i.GetProperty("created").GetBoolean().ShouldBeFalse());

        void ItShouldRenameAndRefuseWhatTheHandlerRefuses() => renamed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "ok", "refused", "refused", "refused"]),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("RentalUnit.NameTaken"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("RentalUnit.NotFound"));

        void ItShouldListTheUnitsWithTheirNewNames() => listed.Json.EnumerateArray()
            .Where(u => u.GetProperty("id").GetGuid() == cottageId || u.GetProperty("id").GetGuid() == flatId || u.GetProperty("id").GetGuid() == garageId)
            .ToDictionary(u => u.GetProperty("id").GetGuid(), u => u.GetProperty("name").GetString())
            .ShouldBe(new Dictionary<Guid, string?> { [cottageId] = renamedCottage, [flatId] = flat.ToUpperInvariant(), [garageId] = untouched });
    }

    [Test]
    public async Task GivenRentAndSharedExpenses_WhenTyingLinesAndSettingSharesThenCommittingAmounts()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid unit = OnlyId(await session.CallListAsync("add_rental_units", new[] { new { name = Unique("Cottage") } }));
        Guid category = (await session.AddCategoryAsync("Rental", parentId: null)).Id;

        ToolResult income = await session.CallListAsync("add_lines", new object[]
        {
            new { categoryId = category, name = "Rent", direction = "income", lineType = "fixed", payers = Payers(owner, 100), beneficiary = new { household = true }, rentalUnitId = unit },
            new { categoryId = category, name = "Unknown unit", direction = "income", lineType = "fixed", payers = Payers(owner, 100), beneficiary = new { household = true }, rentalUnitId = Guid.NewGuid() },
            new { categoryId = category, name = "Expense with unit", direction = "expense", lineType = "fixed", payers = Payers(owner, 100), beneficiary = new { household = true }, rentalUnitId = unit },
        });
        Guid rent = income.Items[0].GetProperty("id").GetGuid();
        Guid electricity = (await session.AddLineAsync(category, "Electricity", Payers(owner, 100), new { household = true })).Id;
        ToolResult shares = await session.CallListAsync("set_rental_shares", new object[]
        {
            new { lineId = electricity, rentalUnitId = unit, percent = 40m, fromMonth = 1 },
            new { lineId = electricity, rentalUnitId = unit, percent = 0m, fromMonth = 7 },
            new { lineId = electricity, rentalUnitId = unit, percent = 150m, fromMonth = 1 },
            new { lineId = electricity, rentalUnitId = Guid.NewGuid(), percent = 10m, fromMonth = 1 },
            new { lineId = rent, rentalUnitId = unit, percent = 10m, fromMonth = 1 },
            new { lineId = Guid.NewGuid(), rentalUnitId = unit, percent = 10m, fromMonth = 1 },
            new { lineId = electricity, rentalUnitId = unit, percent = 10m, fromMonth = 13 },
        });
        ToolResult committed = await session.CommitAsync(1, new[] { new { lineId = rent, amount = "500" }, new { lineId = electricity, amount = "1000" } });
        (LineDto line, _) = await session.ReadLineAsync(rent);
        (LineDto shared, _) = await session.ReadLineAsync(electricity);
        RentalViewDto view = await session.ReadRentalViewAsync(unit);

        ItShouldTieTheIncomeLineToTheUnitAndRefuseTheRest();
        ItShouldSetAndEndTheShareAndRefuseTheRest();
        ItShouldShowTheProfitInTheRentalView();

        void ItShouldTieTheIncomeLineToTheUnitAndRefuseTheRest() => income.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("RentalUnit.NotFound"),
            _ => line.RentalUnitId.ShouldBe(unit));

        void ItShouldSetAndEndTheShareAndRefuseTheRest() => shares.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "refused", "refused", "refused", "refused", "refused"]),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("RentalUnit.NotFound"),
            r => r.Items[5].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"),
            _ => shared.RentalShares!.Select(s => (s.RentalUnitId, s.FromMonth, s.Percent)).ShouldBe([(unit, 1, 40m), (unit, 7, 0m)]));

        void ItShouldShowTheProfitInTheRentalView() => view.ShouldSatisfyAllConditions(
            v => committed.IsError.ShouldBeFalse(committed.Text),
            v => v.Months.Where(m => m.Month <= 6).ShouldAllBe(m => m.IncomePlanned == 500m && m.ExpensesPlanned == 400m && m.ProfitPlanned == 100m),
            v => v.Months.Where(m => m.Month >= 7).ShouldAllBe(m => m.IncomePlanned == 500m && m.ExpensesPlanned == 0m && m.ProfitPlanned == 500m));
    }

    [Test]
    public async Task GivenAMonthThatIsOver_WhenSettingARentalShareFromIt()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 6, 10, 8, 0, 0, TimeSpan.Zero));
        Guid unit = OnlyId(await session.CallListAsync("add_rental_units", new[] { new { name = Unique("Cottage") } }));
        Guid category = (await session.AddCategoryAsync("Rental", parentId: null)).Id;
        Guid electricity = (await session.AddLineAsync(category, "Electricity", Payers(session.Member.Id.Value, 100), new { household = true })).Id;

        ToolResult result = await session.CallListAsync("set_rental_shares", new object[]
        {
            new { lineId = electricity, rentalUnitId = unit, percent = 40m, fromMonth = 3 },
            new { lineId = electricity, rentalUnitId = unit, percent = 40m, fromMonth = 6 },
        });

        ItShouldRefuseTheFrozenMonthAndSaveTheCurrentOne();

        void ItShouldRefuseTheFrozenMonthAndSaveTheCurrentOne() => result.ShouldSatisfyAllConditions(
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["refused", "ok"]),
            r => r.Items[0].GetProperty("code").GetString().ShouldBe("Budget.RentalShareMonthFrozen"));
    }

    [Test]
    public async Task GivenALineTheOwnerPays_WhenSplittingItFromAMonthWithValidAndInvalidSplits()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year, 3, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid partner = await session.AddMemberAsync("Partner");
        Guid category = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid rent = (await session.AddLineAsync(category, "Rent", Payers(owner, 100), new { household = true })).Id;
        Guid water = (await session.AddLineAsync(category, "Water", Payers(owner, 100), new { household = true })).Id;
        (await session.CommitAsync(3, new[] { new { lineId = rent, amount = "1000" }, new { lineId = water, amount = "200" } })).IsError.ShouldBeFalse();

        ToolResult result = await session.CallListAsync("change_payers", new object[]
        {
            new { lineId = rent, fromMonth = 5, payers = new[] { new { userId = owner, percent = 60 }, new { userId = partner, percent = 40 } } },
            new { lineId = water, fromMonth = 5, payers = new[] { new { userId = owner, percent = 50 }, new { userId = partner, percent = 40 } } },
            new { lineId = water, fromMonth = 2, payers = Payers(partner, 100) },
            new { lineId = Guid.NewGuid(), fromMonth = 5, payers = Payers(partner, 100) },
            new { lineId = water, fromMonth = 5, payers = Payers(Guid.NewGuid(), 100) },
            new { lineId = water, fromMonth = 7, payers = Payers(partner, 100) },
        });
        BudgetViewDto ownerView = await session.ReadMemberViewAsync(owner);
        BudgetViewDto partnerView = await session.ReadMemberViewAsync(partner);
        BudgetViewDto household = await session.ReadHouseholdViewAsync();
        (LineDto line, Guid? modifiedBy) = await session.ReadLineAsync(rent);
        Guid? changedBy = await session.ReadModifiedByAsync(rent);

        ItShouldSaveTheValidSplitsAndRefuseTheRest();
        ItShouldFollowTheSplitInEachMembersTotals();
        ItShouldKeepTheHouseholdTotalAndRecordTheMember();

        void ItShouldSaveTheValidSplitsAndRefuseTheRest() => result.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused", "refused", "ok"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.InvalidPayers"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.PayerChangeMonthFrozen"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"),
            r => r.Items[4].GetProperty("code").GetString().ShouldNotBeNullOrEmpty());

        void ItShouldFollowTheSplitInEachMembersTotals()
        {
            decimal[] ownerExpenses = [.. ownerView.Totals.ExpensesPlanned];
            decimal[] partnerExpenses = [.. partnerView.Totals.ExpensesPlanned];
            ownerExpenses.Skip(2).Take(2).ShouldAllBe(m => m == 1200m);
            partnerExpenses.Take(4).ShouldAllBe(m => m == 0m);
            ownerExpenses.Skip(4).Take(2).ShouldAllBe(m => m == 600m + 200m);
            partnerExpenses.Skip(4).Take(2).ShouldAllBe(m => m == 400m);
            ownerExpenses.Skip(6).ShouldAllBe(m => m == 600m);
            partnerExpenses.Skip(6).ShouldAllBe(m => m == 400m + 200m);
        }

        void ItShouldKeepTheHouseholdTotalAndRecordTheMember() => household.ShouldSatisfyAllConditions(
            h => h.Totals.ExpensesPlanned.Skip(2).ShouldAllBe(m => m == 1200m),
            _ => line.Payers.Select(p => (p.UserId, p.Percent)).ShouldBe([(owner, 100)]),
            _ => line.PayerChanges!.Single().FromMonth.ShouldBe(5),
            _ => line.PayerChanges!.Single().Payers.Select(p => (p.UserId, p.Percent)).ShouldBe([(owner, 60), (partner, 40)], ignoreOrder: true),
            _ => changedBy.ShouldBe(owner));
    }

    [Test]
    public async Task GivenCategoriesWithSubcategories_WhenReadingTheBudgetFiltered()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid home = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid rentCategory = (await session.AddCategoryAsync("Rent", home)).Id;
        Guid utilities = (await session.AddCategoryAsync("Utilities", home)).Id;
        Guid food = (await session.AddCategoryAsync("Food", parentId: null)).Id;
        Guid owner = session.Member.Id.Value;
        Guid homeLine = (await session.AddLineAsync(utilities, "Insurance", Payers(owner, 100), new { household = true })).Id;
        Guid rentLine = (await session.AddLineAsync(rentCategory, "Rent", Payers(owner, 100), new { household = true })).Id;
        Guid foodLine = (await session.AddLineAsync(food, "Groceries", Payers(owner, 100), new { household = true })).Id;

        ToolResult everything = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult topLevel = await session.CallAsync("get_budget", new { year = session.Year, categoryIds = new[] { home } });
        ToolResult subcategory = await session.CallAsync("get_budget", new { year = session.Year, categoryIds = new[] { rentCategory } });
        ToolResult byLines = await session.CallAsync("get_budget", new { year = session.Year, lineIds = new[] { rentLine, foodLine } });
        ToolResult both = await session.CallAsync("get_budget", new { year = session.Year, categoryIds = new[] { home }, lineIds = new[] { homeLine, foodLine } });
        ToolResult noFilter = await session.CallAsync("get_budget", new { year = session.Year, categoryIds = Array.Empty<Guid>(), lineIds = Array.Empty<Guid>() });

        ItShouldReadEverythingWithNoFilter();
        ItShouldReadATopLevelCategoryWithItsSubcategoriesLinesOnly();
        ItShouldReadASubcategoryAlone();
        ItShouldReadOnlyTheLinesAsked();
        ItShouldKeepOnlyLinesThatMatchBothFilters();
        ItShouldKeepTheVersionAndTriggersWhole();
        ItShouldTreatEmptyFiltersAsNone();

        void ItShouldReadEverythingWithNoFilter() => LineIds(everything).ShouldBe([homeLine, rentLine, foodLine], ignoreOrder: true);

        void ItShouldReadATopLevelCategoryWithItsSubcategoriesLinesOnly() => LineIds(topLevel).ShouldBe([homeLine, rentLine], ignoreOrder: true);

        void ItShouldReadASubcategoryAlone() => LineIds(subcategory).ShouldBe([rentLine]);

        void ItShouldReadOnlyTheLinesAsked() => byLines.ShouldSatisfyAllConditions(
            r => LineIds(r).ShouldBe([rentLine, foodLine], ignoreOrder: true),
            r => r.Json.GetProperty("categories").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ShouldBe([rentCategory, food], ignoreOrder: true));

        void ItShouldKeepOnlyLinesThatMatchBothFilters() => LineIds(both).ShouldBe([homeLine]);

        void ItShouldKeepTheVersionAndTriggersWhole() => topLevel.Json.GetProperty("version").GetString().ShouldBe(everything.Json.GetProperty("version").GetString());

        void ItShouldTreatEmptyFiltersAsNone() => LineIds(noFilter).Count().ShouldBe(3);

        static IEnumerable<Guid> LineIds(ToolResult plan) => plan.Json.GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("lines").EnumerateArray()).Select(l => l.GetProperty("id").GetGuid());
    }

    [Test]
    public async Task GivenIdsNotInTheBudget_WhenReadingTheBudgetFilteredAndReadingTotals()
    {
        await using Session session = await Session.StartAsync(fixture);
        Guid category = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid line = (await session.AddLineAsync(category, "Rent", Payers(session.Member.Id.Value, 100), new { household = true })).Id;
        Guid missing = Guid.NewGuid();

        ToolResult unknownCategory = await session.CallAsync("get_budget", new { year = session.Year, categoryIds = new[] { category, missing } });
        ToolResult unknownLine = await session.CallAsync("get_budget", new { year = session.Year, lineIds = new[] { line, missing } });
        ToolResult unknownMember = await session.CallAsync("get_totals", new { year = session.Year, memberId = missing });
        ToolResult unknownUnit = await session.CallAsync("get_totals", new { year = session.Year, rentalUnitId = missing });
        ToolResult twoFilters = await session.CallAsync("get_totals", new { year = session.Year, memberId = session.Member.Id.Value, household = true });
        ToolResult noBudget = await session.CallAsync("get_totals", new { year = session.Year + 1000 });

        ItShouldRefuseEachWithTheReason();

        void ItShouldRefuseEachWithTheReason() => new[] { unknownCategory, unknownLine, unknownMember, unknownUnit, twoFilters, noBudget }.ShouldSatisfyAllConditions(
            r => r.ShouldAllBe(x => x.IsError),
            r => r[0].Text.ShouldContain("Budget.CategoryNotFound"),
            r => r[0].Text.ShouldContain(missing.ToString()),
            r => r[1].Text.ShouldContain("Budget.LineNotFound"),
            r => r[1].Text.ShouldContain(missing.ToString()),
            r => r[2].Text.ShouldContain("Member"),
            r => r[3].Text.ShouldContain("RentalUnit.NotFound"),
            r => r[4].Text.ShouldContain("at most one"),
            r => r[5].Text.ShouldContain("Budget.NotFound"));
    }

    [Test]
    public async Task GivenMembersPayslipsAndARentalUnit_WhenReadingTotals()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid partner = await session.AddMemberAsync("Partner");
        Guid unit = OnlyId(await session.CallListAsync("add_rental_units", new[] { new { name = Unique("Cottage") } }));
        Guid pay = (await session.AddCategoryAsync("Pay", parentId: null)).Id;
        Guid home = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid salary = (await session.AddLineAsync(pay, "Salary", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        Guid paye = (await session.AddLineAsync(pay, "PAYE", Payers(owner, 100), new { household = true }, lineType: "variable")).Id;
        Guid payslip = OnlyId(await session.CallListAsync("add_payslips", new[] { new { ownerId = owner, name = "Main job" } }));
        (await session.CallListAsync("change_lines", new object[]
        {
            new { lineId = salary, payslipId = payslip, payslipKind = "earning" },
            new { lineId = paye, payslipId = payslip, payslipKind = "tax" },
        })).IsError.ShouldBeFalse();
        Guid rent = OnlyId(await session.CallListAsync("add_lines", new[]
        {
            new { categoryId = home, name = "Rent", direction = "income", lineType = "fixed", payers = Payers(owner, 100), beneficiary = new { household = true }, rentalUnitId = (Guid?)unit },
        }));
        Guid electricity = (await session.AddLineAsync(home, "Electricity", [new { userId = owner, percent = 60 }, new { userId = partner, percent = 40 }], new { household = true })).Id;
        Guid groceries = (await session.AddLineAsync(home, "Groceries", Payers(partner, 100), new { household = true })).Id;
        (await session.CallListAsync("set_rental_shares", new[] { new { lineId = electricity, rentalUnitId = unit, percent = 25m, fromMonth = 1 } })).IsError.ShouldBeFalse();
        (await session.CommitAsync(1, new[]
        {
            new { lineId = salary, amount = "30000.50" },
            new { lineId = paye, amount = "6000.25" },
            new { lineId = rent, amount = "4500" },
            new { lineId = electricity, amount = "1333.33" },
            new { lineId = groceries, amount = "2000" },
        })).IsError.ShouldBeFalse();
        (await session.CommitAsync(7, new[] { new { lineId = salary, amount = "33000" }, new { lineId = electricity, amount = "1500" } })).IsError.ShouldBeFalse();

        BudgetViewDto ownerView = await session.ReadMemberViewAsync(owner);
        BudgetViewDto partnerView = await session.ReadMemberViewAsync(partner);
        BudgetViewDto householdView = await session.ReadHouseholdViewAsync();
        RentalViewDto unitView = await session.ReadRentalViewAsync(unit);
        ToolResult member = await session.CallAsync("get_totals", new { year = session.Year, memberId = owner });
        ToolResult household = await session.CallAsync("get_totals", new { year = session.Year, household = true });
        ToolResult rental = await session.CallAsync("get_totals", new { year = session.Year, rentalUnitId = unit });
        ToolResult all = await session.CallAsync("get_totals", new { year = session.Year });

        ItShouldGiveAMembersTotalsAsTheirPersonalViewHasThem();
        ItShouldIncludeThePayslipsNetPay();
        ItShouldGiveTheHouseholdsTotalsAsTheHouseholdViewHasThem();
        ItShouldGiveARentalUnitsTotalsAsTheRentalViewHasThem();
        ItShouldGiveEverythingWithNoFilter();

        void ItShouldGiveAMembersTotalsAsTheirPersonalViewHasThem() => member.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetProperty("household").ValueKind.ShouldBe(JsonValueKind.Null),
            r => r.Json.GetProperty("rentalUnits").GetArrayLength().ShouldBe(0),
            r => Members(r).ShouldBe([owner]),
            r => MonthsOf(r.Json.GetProperty("members")[0]).ShouldBe(Expected(ownerView)));

        void ItShouldIncludeThePayslipsNetPay() => member.Json.GetProperty("members")[0].GetProperty("months")[0].GetProperty("income").GetString()
            .ShouldBe(Rand(ownerView.Payslips.Single().NetPay[0] + ownerView.Lines.Where(l => l.Direction == "Income").Sum(l => l.Planned[0])));

        void ItShouldGiveTheHouseholdsTotalsAsTheHouseholdViewHasThem() => household.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetProperty("members").GetArrayLength().ShouldBe(0),
            r => MonthsOf(r.Json.GetProperty("household")).ShouldBe(Expected(householdView)));

        void ItShouldGiveARentalUnitsTotalsAsTheRentalViewHasThem() => rental.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetProperty("household").ValueKind.ShouldBe(JsonValueKind.Null),
            r => r.Json.GetProperty("members").GetArrayLength().ShouldBe(0),
            r => r.Json.GetProperty("rentalUnits").EnumerateArray().Single().GetProperty("rentalUnitId").GetGuid().ShouldBe(unit),
            r => r.Json.GetProperty("rentalUnits")[0].GetProperty("months").EnumerateArray()
                .Select(m => (m.GetProperty("month").GetInt32(), m.GetProperty("income").GetString(), m.GetProperty("expenses").GetString(), m.GetProperty("profit").GetString()))
                .ShouldBe(unitView.Months.Select(m => (m.Month, (string?)Rand(m.IncomePlanned), (string?)Rand(m.ExpensesPlanned), (string?)Rand(m.ProfitPlanned)))));

        void ItShouldGiveEverythingWithNoFilter() => all.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => MonthsOf(r.Json.GetProperty("household")).ShouldBe(Expected(householdView)),
            r => Members(r).ShouldContain(owner),
            r => Members(r).ShouldContain(partner),
            r => MonthsOf(r.Json.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("memberId").GetGuid() == partner)).ShouldBe(Expected(partnerView)),
            r => r.Json.GetProperty("rentalUnits").EnumerateArray().Select(u => u.GetProperty("rentalUnitId").GetGuid()).ShouldContain(unit));

        static IEnumerable<Guid> Members(ToolResult r) => r.Json.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("memberId").GetGuid());

        static IEnumerable<(int, string?, string?, string?)> MonthsOf(JsonElement element) =>
            (element.ValueKind == JsonValueKind.Array ? element : element.GetProperty("months")).EnumerateArray()
                .Select(m => (m.GetProperty("month").GetInt32(), m.GetProperty("income").GetString(), m.GetProperty("expenses").GetString(), m.GetProperty("net").GetString()))
                .ToArray();

        static IEnumerable<(int, string?, string?, string?)> Expected(BudgetViewDto view) => Enumerable.Range(0, 12)
            .Select(i => (i + 1, (string?)Rand(view.Totals.IncomePlanned[i]), (string?)Rand(view.Totals.ExpensesPlanned[i]), (string?)Rand(view.Totals.NetPlanned[i])))
            .ToArray();
    }

    [Test]
    public async Task GivenAWhoPaysEffectOnAJuneTrigger_WhenTheTriggerMovesToAugust()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid partner = await session.AddMemberAsync("Partner");
        Guid category = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid helper = (await session.AddLineAsync(category, "House help", Payers(owner, 100), new { household = true })).Id;
        (await session.CommitAsync(1, new[] { new { lineId = helper, amount = "1000" } })).IsError.ShouldBeFalse();
        Guid trigger = OnlyId(await session.CallListAsync("add_triggers", new[] { new { name = "Partner takes over", expectedMonth = 6 } }));

        ToolResult added = await session.CallListAsync("add_triggered_payers", new object[]
        {
            new { lineId = helper, triggerId = trigger, payers = Payers(partner, 100) },
            new { lineId = helper, triggerId = trigger, payers = new[] { new { userId = owner, percent = 50 } } },
            new { lineId = helper, triggerId = Guid.NewGuid(), payers = Payers(partner, 100) },
            new { lineId = Guid.NewGuid(), triggerId = trigger, payers = Payers(partner, 100) },
            new { lineId = helper, triggerId = trigger, payers = Payers(Guid.NewGuid(), 100) },
        });
        Guid effect = added.Items[0].GetProperty("id").GetGuid();
        ToolResult beforeMove = await session.CallAsync("get_totals", new { year = session.Year, memberId = partner });
        ToolResult refusedRemoval = await session.CallListAsync("remove_triggers", new[] { trigger });
        ToolResult moved = await session.CallListAsync("change_triggers", new[] { new { triggerId = trigger, expectedMonth = 8 } });
        ToolResult afterMove = await session.CallAsync("get_totals", new { year = session.Year, memberId = partner });
        ToolResult ownerAfterMove = await session.CallAsync("get_totals", new { year = session.Year, memberId = owner });
        ToolResult budget = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult removed = await session.CallListAsync("remove_triggered_payers", new[] { effect, effect, Guid.NewGuid() });
        ToolResult afterRemoval = await session.CallAsync("get_totals", new { year = session.Year, memberId = partner });
        ToolResult triggerRemoved = await session.CallListAsync("remove_triggers", new[] { trigger });

        ItShouldAddTheEffectAndRefuseTheRest();
        ItShouldShowTheEffectOnTheLine();
        ItShouldMoveThePartnersTotalsToAugust();
        ItShouldRefuseRemovingATriggerThatHasAnEffect();
        ItShouldRemoveTheEffectAndRefuseAnUnknownOne();

        void ItShouldAddTheEffectAndRefuseTheRest() => added.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.InvalidPayers"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("Budget.TriggerNotFound"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"),
            r => r.Items[4].GetProperty("code").GetString().ShouldNotBeNullOrEmpty());

        void ItShouldShowTheEffectOnTheLine() => budget.Json.GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("lines").EnumerateArray())
            .Single(l => l.GetProperty("id").GetGuid() == helper)
            .GetProperty("triggeredPayers").EnumerateArray().Single().ShouldSatisfyAllConditions(
                e => e.GetProperty("id").GetGuid().ShouldBe(effect),
                e => e.GetProperty("triggerId").GetGuid().ShouldBe(trigger),
                e => e.GetProperty("payers").EnumerateArray().Single().GetProperty("userId").GetGuid().ShouldBe(partner));

        void ItShouldMoveThePartnersTotalsToAugust() => ShouldSatisfyAll(
            () => ExpensesOf(beforeMove).ShouldBe(["0.00", "0.00", "0.00", "0.00", "0.00", "1000.00", "1000.00", "1000.00", "1000.00", "1000.00", "1000.00", "1000.00"]),
            () => moved.Items.Single().GetProperty("status").GetString().ShouldBe("ok"),
            () => ExpensesOf(afterMove).ShouldBe(["0.00", "0.00", "0.00", "0.00", "0.00", "0.00", "0.00", "1000.00", "1000.00", "1000.00", "1000.00", "1000.00"]),
            () => ExpensesOf(ownerAfterMove).ShouldBe(["1000.00", "1000.00", "1000.00", "1000.00", "1000.00", "1000.00", "1000.00", "0.00", "0.00", "0.00", "0.00", "0.00"]));

        void ItShouldRefuseRemovingATriggerThatHasAnEffect() => refusedRemoval.Items.Single().ShouldSatisfyAllConditions(
            i => i.GetProperty("code").GetString().ShouldBe("Budget.TriggerHasEffects"),
            i => i.GetProperty("reason").GetString().ShouldContain("follow it. Remove those first. On a line, use"),
            i => i.GetProperty("reason").GetString().ShouldContain("remove_triggered_payers"));

        void ItShouldRemoveTheEffectAndRefuseAnUnknownOne() => ShouldSatisfyAll(
            () => removed.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused"]),
            () => removed.Items[1].GetProperty("code").GetString().ShouldBe("Budget.TriggerEffectNotFound"),
            () => removed.Items[2].GetProperty("code").GetString().ShouldBe("Budget.TriggerEffectNotFound"),
            () => ExpensesOf(afterRemoval).ShouldBe(Enumerable.Repeat("0.00", 12)),
            () => triggerRemoved.Items.Single().GetProperty("status").GetString().ShouldBe("ok"));
    }

    [Test]
    public async Task GivenARentalShareEffectOnATrigger_WhenReadingTheRentalUnitsTotals()
    {
        await using Session session = await Session.StartAsync(fixture, now: year => new DateTimeOffset(year - 1, 11, 10, 8, 0, 0, TimeSpan.Zero));
        Guid owner = session.Member.Id.Value;
        Guid unit = OnlyId(await session.CallListAsync("add_rental_units", new[] { new { name = Unique("Cottage") } }));
        Guid category = (await session.AddCategoryAsync("Home", parentId: null)).Id;
        Guid electricity = (await session.AddLineAsync(category, "Electricity", Payers(owner, 100), new { household = true })).Id;
        Guid rent = OnlyId(await session.CallListAsync("add_lines", new[]
        {
            new { categoryId = category, name = "Rent", direction = "income", lineType = "fixed", payers = Payers(owner, 100), beneficiary = new { household = true }, rentalUnitId = (Guid?)unit },
        }));
        (await session.CommitAsync(1, new[] { new { lineId = electricity, amount = "1000" }, new { lineId = rent, amount = "500" } })).IsError.ShouldBeFalse();
        Guid trigger = OnlyId(await session.CallListAsync("add_triggers", new[] { new { name = "Tenant moves in", expectedMonth = 4 } }));

        ToolResult added = await session.CallListAsync("add_triggered_rental_shares", new object[]
        {
            new { lineId = electricity, triggerId = trigger, rentalUnitId = unit, percent = 40m },
            new { lineId = electricity, triggerId = trigger, rentalUnitId = unit, percent = 150m },
            new { lineId = electricity, triggerId = trigger, rentalUnitId = Guid.NewGuid(), percent = 10m },
            new { lineId = rent, triggerId = trigger, rentalUnitId = unit, percent = 10m },
            new { lineId = electricity, triggerId = Guid.NewGuid(), rentalUnitId = unit, percent = 10m },
            new { lineId = Guid.NewGuid(), triggerId = trigger, rentalUnitId = unit, percent = 10m },
        });
        Guid effect = added.Items[0].GetProperty("id").GetGuid();
        ToolResult rental = await session.CallAsync("get_totals", new { year = session.Year, rentalUnitId = unit });
        ToolResult budget = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult removed = await session.CallListAsync("remove_triggered_rental_shares", new[] { effect, Guid.NewGuid() });
        ToolResult afterRemoval = await session.CallAsync("get_totals", new { year = session.Year, rentalUnitId = unit });

        ItShouldAddTheShareAndRefuseTheRest();
        ItShouldShowTheShareOnTheLine();
        ItShouldCarryTheSharesExpensesFromTheTriggersMonth();
        ItShouldRemoveTheShare();

        void ItShouldAddTheShareAndRefuseTheRest() => added.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused", "refused", "refused", "refused", "refused"]),
            r => r.Items[1].GetProperty("code").GetString().ShouldBe("Budget.InvalidRentalShare"),
            r => r.Items[2].GetProperty("code").GetString().ShouldBe("RentalUnit.NotFound"),
            r => r.Items[3].GetProperty("code").GetString().ShouldBe("Budget.RentalShareNotExpense"),
            r => r.Items[4].GetProperty("code").GetString().ShouldBe("Budget.TriggerNotFound"),
            r => r.Items[5].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound"));

        void ItShouldShowTheShareOnTheLine() => budget.Json.GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("lines").EnumerateArray())
            .Single(l => l.GetProperty("id").GetGuid() == electricity)
            .GetProperty("triggeredRentalShares").EnumerateArray().Single().ShouldSatisfyAllConditions(
                e => e.GetProperty("id").GetGuid().ShouldBe(effect),
                e => e.GetProperty("triggerId").GetGuid().ShouldBe(trigger),
                e => e.GetProperty("rentalUnitId").GetGuid().ShouldBe(unit),
                e => e.GetProperty("percent").GetDecimal().ShouldBe(40m));

        void ItShouldCarryTheSharesExpensesFromTheTriggersMonth() => ExpensesOfUnit(rental)
            .ShouldBe(["0.00", "0.00", "0.00", "400.00", "400.00", "400.00", "400.00", "400.00", "400.00", "400.00", "400.00", "400.00"]);

        void ItShouldRemoveTheShare() => ShouldSatisfyAll(
            () => removed.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "refused"]),
            () => removed.Items[1].GetProperty("code").GetString().ShouldBe("Budget.TriggerEffectNotFound"),
            () => ExpensesOfUnit(afterRemoval).ShouldBe(Enumerable.Repeat("0.00", 12)));
    }

    private static void ShouldSatisfyAll(params Action[] checks)
    {
        foreach (Action check in checks)
        {
            check();
        }
    }

    private static string?[] ExpensesOf(ToolResult totals) => [.. totals.Json.GetProperty("members").EnumerateArray().Single()
        .GetProperty("months").EnumerateArray().Select(m => m.GetProperty("expenses").GetString())];

    private static string?[] ExpensesOfUnit(ToolResult totals) => [.. totals.Json.GetProperty("rentalUnits").EnumerateArray().Single()
        .GetProperty("months").EnumerateArray().Select(m => m.GetProperty("expenses").GetString())];

    private static string Rand(decimal amount) => amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

    private static Guid OnlyId(ToolResult result)
    {
        result.IsError.ShouldBeFalse(result.Text);
        JsonElement item = result.Items.ShouldHaveSingleItem();
        item.GetProperty("status").GetString().ShouldBe("ok", result.Text);
        return item.GetProperty("id").GetGuid();
    }

    private static object[] Payers(Guid userId, int percent) => [new { userId, percent }];

    private static object LineItem(Guid categoryId, string name, object[] payers, object beneficiary, bool canBeCut = false, string lineType = "fixed") => new
    {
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

        /// <summary>The answer of a list tool for each item, in the order the items were sent.</summary>
        public IReadOnlyList<JsonElement> Items => [.. Json.GetProperty("items").EnumerateArray().Select(i => i.Clone())];
    }

    /// <summary>One signed-in member, one budget year, and a way to call the tools as that member.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly McpBudgetFactory _factory;
        private readonly HttpClient _client;
        private readonly string _token;
        private int _id;

        private Session(McpBudgetFactory factory, User member, int year, FakeTimeProvider? clock, string[]? roles)
        {
            _factory = factory;
            Clock = clock;
            Member = member;
            Year = year;
            _client = factory.CreateClient();
            _token = factory.Issuer.Issue(oid: member.ExternalId.Value, roles: roles);
        }

        public User Member { get; }

        public int Year { get; }

        public IServiceProvider Services => _factory.Services;

        /// <summary>The clock the app reads, when the session was started with a time.</summary>
        public FakeTimeProvider? Clock { get; }

        public static async Task<Session> StartAsync(PostgresApiFixture fixture, Func<int, DateTimeOffset>? now = null, params string[]? roles)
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

            return new Session(factory, member, year, clock, roles);
        }

        /// <summary>Gives a payslip a known tax, which only the UI can do.</summary>
        public async Task SetKnownTaxAsync(Guid payslip, SetKnownTaxRequest known)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            (await scope.ServiceProvider.GetRequiredService<PayslipTaxHandlers>().SetAsync(Year, payslip, known, Cancellation)).IsSuccess.ShouldBeTrue();
        }

        public async Task SetUpPackageAsync(Guid payslip, SetUpPackageRequest known)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            (await scope.ServiceProvider.GetRequiredService<PayslipPackageHandlers>().SetUpAsync(Year, payslip, known, Cancellation)).IsSuccess.ShouldBeTrue();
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
            await CallAsync("commit_amounts", new { year = Year, version, fromMonth, items = changes });

        public async Task<ToolResult> AddSeasonalAsync(object items) =>
            await CallAsync("add_seasonal_variations", new { year = Year, version = await ReadVersionAsync(), items });

        /// <summary>A line's seasonal variations in a <c>get_budget</c> result.</summary>
        public IEnumerable<JsonElement> Variations(ToolResult plan, Guid lineId) => plan.Json.GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("lines").EnumerateArray())
            .Single(l => l.GetProperty("id").GetGuid() == lineId)
            .GetProperty("seasonalVariations").EnumerateArray();

        /// <summary>Calls a list tool as Claude does: reads the budget's version with get_budget, then calls with it.</summary>
        public async Task<ToolResult> CallListAsync(string tool, object items) =>
            await CallAsync(tool, new { year = Year, version = await ReadVersionAsync(), items });

        /// <summary>
        /// Has the list run against a budget this request has loaded, the app change the budget, and then the list save
        /// with the version loaded: the change lands between the check and the save.
        /// </summary>
        public async Task<McpException?> RunAListAfterAChangeAsync()
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            ToolList list = scope.ServiceProvider.GetRequiredService<ToolList>();
            BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            string version = context.VersionOf((await context.LoadBudgetAsync(Year, Cancellation))!);
            await ChangeInTheAppAsync();

            try
            {
                await list.RunAsync(
                    Year,
                    version,
                    ["Added by the list"],
                    async (name, position) => (await budgets.AddCategoryAsync(Year, name, null, Cancellation, save: false)).IsSuccess
                        ? ItemAnswer.Ok(position, Guid.NewGuid(), name)
                        : ItemAnswer.Refused(position, null, name, "refused"),
                    Cancellation);
                return null;
            }
            catch (McpException exception)
            {
                return exception;
            }
        }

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

        /// <summary>Changes the budget the way a member does in the app, through a handler of its own.</summary>
        public async Task ChangeInTheAppAsync()
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            (await scope.ServiceProvider.GetRequiredService<BudgetHandlers>().AddCategoryAsync(Year, "Added in the app", null, Cancellation)).IsSuccess.ShouldBeTrue();
        }

        public async Task<AddResult> AddCategoryAsync(string name, Guid? parentId)
        {
            ToolResult result = await CallListAsync("add_categories", new[] { new { name, parentId } });
            return OnlyAdded(result);
        }

        public async Task<AddResult> AddLineAsync(Guid categoryId, string name, object[] payers, object beneficiary, bool canBeCut = false, string lineType = "fixed")
        {
            ToolResult result = await CallListAsync("add_lines", new[] { LineItem(categoryId, name, payers, beneficiary, canBeCut, lineType) });
            return OnlyAdded(result);
        }

        public async Task<AddResult> AddTagAsync(string name) =>
            OnlyAdded(await CallListAsync("add_beneficiary_tags", new[] { new { name } }));

        private static AddResult OnlyAdded(ToolResult result)
        {
            result.IsError.ShouldBeFalse(result.Text);
            JsonElement item = result.Items.ShouldHaveSingleItem();
            item.GetProperty("status").GetString().ShouldBe("ok", result.Text);
            return new AddResult(item.GetProperty("id").GetGuid(), item.GetProperty("created").GetBoolean());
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

        /// <summary>Sets who last modified the year's budget straight in the database, so a later change has to replace it.</summary>
        public async Task StampModifiedByAsync(Guid userId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            DbContext db = (DbContext)scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            (await db.Database.ExecuteSqlAsync($"UPDATE budget.budgets SET modified_by = {userId} WHERE year = {Year}", Cancellation)).ShouldBe(1);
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

        public async Task<Guid> AddMemberAsync(string name) =>
            (await _factory.AddMemberAsync(Guid.NewGuid().ToString(), name, Cancellation)).Id.Value;

        public async Task<BudgetViewDto> ReadMemberViewAsync(Guid userId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<BudgetViewHandlers>().GetMemberAsync(Year, userId, Cancellation)).Value;
        }

        public async Task<BudgetViewDto> ReadHouseholdViewAsync()
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<BudgetViewHandlers>().GetHouseholdAsync(Year, Cancellation)).Value;
        }

        public async Task<RentalViewDto> ReadRentalViewAsync(Guid rentalUnitId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            Result<RentalViewDto, BudgetError> view = await scope.ServiceProvider.GetRequiredService<RentalViewHandlers>().GetAsync(Year, rentalUnitId, Cancellation);
            return view.Value;
        }

        public async Task<(LineDto Line, Guid? CreatedBy)> ReadLineAsync(Guid lineId)
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == Year, Cancellation);
            Line line = budget.Lines.Single(l => l.Id == new LineId(lineId));

            return (BudgetLineHandlers.ToDto(line, budget), line.CreatedBy?.Value);
        }

        /// <summary>Asks one of the app's handlers, as the app does.</summary>
        public async Task<T> AskAsync<THandlers, T>(Func<THandlers, Task<T>> ask)
            where THandlers : notnull
        {
            using IServiceScope scope = _factory.Services.CreateScope();
            return await ask(scope.ServiceProvider.GetRequiredService<THandlers>());
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _factory.DisposeAsync();
        }
    }
}
