using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The endpoints for triggered who-pays changes and triggered rental shares against a real PostgreSQL database, with
/// the current month pinned to May of the budget's year unless a test says otherwise.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetTriggerEffectEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MonthOf(int year, int month) => new(year, month, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberAddsATriggeredSplitAndItIsStoredAndListed()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        Guid ben = (await ProvisionAsync(factory)).Id.Value;
        List<PayerDto> split = [new(s.Member, 30), new(ben, 70)];

        HttpResponseMessage response = await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, split));
        TriggeredPayersDto? added = await response.Content.ReadFromJsonAsync<TriggeredPayersDto>(Json, Cancellation);
        Line stored = await StoredLineAsync(factory, year, s.Line.Id);
        PlanLineDto planned = await PlanLineAsync(client, year, s.Line.Id);
        LineDto line = await ReadLineAsync(client, year, s.Line.Id);

        ItShouldAnswerCreated();
        ItShouldStoreTheSplit();
        ItShouldListItOnThePlanAndTheLine();
        ItShouldFollowItInWhoPaysFromTheTriggersMonth();

        void ItShouldAnswerCreated() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            r => r.Headers.Location.ShouldBe(new Uri($"/api/budgets/{year}/lines/{s.Line.Id}/triggered-payers/{added!.Id}", UriKind.Relative)),
            _ => added.ShouldNotBeNull().ShouldSatisfyAllConditions(
                a => a.LineId.ShouldBe(s.Line.Id),
                a => a.TriggerId.ShouldBe(s.Trigger.Id),
                a => a.Payers.ShouldBe(split, ignoreOrder: true)));

        void ItShouldStoreTheSplit() => stored.TriggeredPayerChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Id.Value.ShouldBe(added!.Id),
            c => c.Payers.Select(p => (p.UserId.Value, p.Percent)).ShouldBe([(s.Member, 30), (ben, 70)], ignoreOrder: true));

        void ItShouldListItOnThePlanAndTheLine()
        {
            planned.TriggeredPayers.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(added!.Id);
            line.TriggeredPayers.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(added!.Id);
        }

        void ItShouldFollowItInWhoPaysFromTheTriggersMonth()
        {
            Dictionary<TriggerId, int> months = new() { [new TriggerId(s.Trigger.Id)] = 6 };
            stored.PayersFor(5, months).ShouldHaveSingleItem().Percent.ShouldBe(100);
            stored.PayersFor(6, months).Count.ShouldBe(2);
        }
    }

    [Test]
    public async Task AMemberAddsATriggeredShareAndItIsStoredListedAndShownInTheRentalView()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        RentalUnitDto unit = await AddUnitAsync(client);
        (await client.PostAsJsonAsync($"/api/budgets/{year}/commits", new CommitRequest(5, [new LineAmountDto(s.Line.Id, 2_000)]), Cancellation))
            .EnsureSuccessStatusCode();

        HttpResponseMessage response = await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(s.Trigger.Id, unit.Id, 25m));
        TriggeredRentalShareDto? added = await response.Content.ReadFromJsonAsync<TriggeredRentalShareDto>(Json, Cancellation);
        Line stored = await StoredLineAsync(factory, year, s.Line.Id);
        PlanLineDto planned = await PlanLineAsync(client, year, s.Line.Id);
        HttpResponseMessage rentalResponse = await client.GetAsync($"/api/budgets/{year}/views/rental-units/{unit.Id}", Cancellation);
        RentalViewDto? rental = await rentalResponse.Content.ReadFromJsonAsync<RentalViewDto>(Json, Cancellation);

        ItShouldAnswerCreated();
        ItShouldStoreTheShare();
        ItShouldListItOnThePlan();
        ItShouldShowTheRentalUnitTheShareFromTheTriggersMonth();

        void ItShouldAnswerCreated() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            r => r.Headers.Location.ShouldBe(new Uri($"/api/budgets/{year}/lines/{s.Line.Id}/triggered-rental-shares/{added!.Id}", UriKind.Relative)),
            _ => added.ShouldBe(new TriggeredRentalShareDto(added!.Id, s.Line.Id, s.Trigger.Id, unit.Id, 25m)));

        void ItShouldStoreTheShare() => stored.TriggeredRentalShares.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            share => share.Id.Value.ShouldBe(added!.Id),
            share => share.RentalUnitId.Value.ShouldBe(unit.Id),
            share => share.Percent.ShouldBe(25m));

        void ItShouldListItOnThePlan() =>
            planned.TriggeredRentalShares.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(added!.Id);

        void ItShouldShowTheRentalUnitTheShareFromTheTriggersMonth() => rental.ShouldNotBeNull().Months.ShouldSatisfyAllConditions(
            m => m[4].ExpensesPlanned.ShouldBe(0m),
            m => m[5].ExpensesPlanned.ShouldBe(500m));
    }

    [Test]
    public async Task ATriggerMovingFromJuneToAugustMovesTheSplitAndTheMembersTotals()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        Guid ben = (await ProvisionAsync(factory)).Id.Value;
        (await client.PostAsJsonAsync($"/api/budgets/{year}/commits", new CommitRequest(5, [new LineAmountDto(s.Line.Id, 1_000)]), Cancellation))
            .EnsureSuccessStatusCode();
        (await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, [new(s.Member, 30), new(ben, 70)])))
            .EnsureSuccessStatusCode();

        BudgetViewDto before = await GetViewAsync(client, year, s.Member);
        HttpResponseMessage moved = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/triggers/{s.Trigger.Id}", new UpdateTriggerRequest(null, 8), Cancellation);
        BudgetViewDto after = await GetViewAsync(client, year, s.Member);
        BudgetViewDto benAfter = await GetViewAsync(client, year, ben);

        moved.StatusCode.ShouldBe(HttpStatusCode.OK);
        before.Totals.ExpensesPlanned.Skip(4).Take(5).ShouldBe([1_000m, 300m, 300m, 300m, 300m]);
        after.Totals.ExpensesPlanned.Skip(4).Take(5).ShouldBe([1_000m, 1_000m, 1_000m, 300m, 300m]);
        benAfter.Totals.ExpensesPlanned.Skip(4).Take(5).ShouldBe([0m, 0m, 0m, 700m, 700m]);
    }

    [Test]
    public async Task MonthsThatAreOverKeepTheSplitWhenTheTriggerMovesLater()
    {
        int year = TestYears.Next();
        Guid member;
        Guid triggerId;
        Guid lineId;
        Guid ben;
        await using (PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, MonthOf(year, 5)))
        {
            using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
            Setup s = await SetUpAsync(may, client, year);
            ben = (await ProvisionAsync(may)).Id.Value;
            (await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, [new(s.Member, 30), new(ben, 70)])))
                .EnsureSuccessStatusCode();
            (member, triggerId, lineId) = (s.Member, s.Trigger.Id, s.Line.Id);
        }

        await using PostgresTestWebApplicationFactory august = fixture.CreateFactory(BudgetOn, MonthOf(year, 8));
        using HttpClient later = await august.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        HttpResponseMessage moved = await later.PatchAsJsonAsync(
            $"/api/budgets/{year}/triggers/{triggerId}", new UpdateTriggerRequest(null, 10), Cancellation);
        Line stored = await StoredLineAsync(august, year, lineId);
        Dictionary<TriggerId, int> months = new() { [new TriggerId(triggerId)] = 10 };

        moved.StatusCode.ShouldBe(HttpStatusCode.OK);
        stored.PayersFor(6, months).Count.ShouldBe(2);
        stored.PayersFor(7, months).Count.ShouldBe(2);
        stored.PayersFor(8, months).ShouldHaveSingleItem().UserId.Value.ShouldBe(member);
        stored.PayersFor(9, months).ShouldHaveSingleItem().UserId.Value.ShouldBe(member);
        stored.PayersFor(10, months).Count.ShouldBe(2);
        stored.KeptPayers.Select(k => k.Month).Distinct().Order().ShouldBe([6, 7]);
    }

    [Test]
    public async Task RemovingAnEffectAnswersNoContentAndAnUnknownOneNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        RentalUnitDto unit = await AddUnitAsync(client);
        TriggeredPayersDto payers = (await (await AddPayersAsync(
            client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, [new(s.Member, 100)]))).Content
            .ReadFromJsonAsync<TriggeredPayersDto>(Json, Cancellation))!;
        TriggeredRentalShareDto share = (await (await AddShareAsync(
            client, year, s.Line.Id, new TriggeredRentalShareRequest(s.Trigger.Id, unit.Id, 10m))).Content
            .ReadFromJsonAsync<TriggeredRentalShareDto>(Json, Cancellation))!;

        HttpResponseMessage unknownPayers = await client.DeleteAsync($"/api/budgets/{year}/lines/{s.Line.Id}/triggered-payers/{Guid.NewGuid()}", Cancellation);
        HttpResponseMessage unknownShare = await client.DeleteAsync($"/api/budgets/{year}/lines/{s.Line.Id}/triggered-rental-shares/{Guid.NewGuid()}", Cancellation);
        HttpResponseMessage unknownLine = await client.DeleteAsync($"/api/budgets/{year}/lines/{Guid.NewGuid()}/triggered-payers/{payers.Id}", Cancellation);
        HttpResponseMessage removedPayers = await client.DeleteAsync($"/api/budgets/{year}/lines/{s.Line.Id}/triggered-payers/{payers.Id}", Cancellation);
        HttpResponseMessage removedShare = await client.DeleteAsync($"/api/budgets/{year}/lines/{s.Line.Id}/triggered-rental-shares/{share.Id}", Cancellation);
        Line stored = await StoredLineAsync(factory, year, s.Line.Id);

        await ItShouldBeRefused(unknownPayers, HttpStatusCode.NotFound, "Budget.TriggerEffectNotFound");
        await ItShouldBeRefused(unknownShare, HttpStatusCode.NotFound, "Budget.TriggerEffectNotFound");
        await ItShouldBeRefused(unknownLine, HttpStatusCode.NotFound, "Budget.LineNotFound");
        removedPayers.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        removedShare.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        stored.TriggeredPayerChanges.ShouldBeEmpty();
        stored.TriggeredRentalShares.ShouldBeEmpty();
    }

    [Test]
    public async Task ATriggerWithAnEffectCantBeDeletedUntilTheEffectIsRemoved()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        TriggeredPayersDto payers = (await (await AddPayersAsync(
            client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, [new(s.Member, 100)]))).Content
            .ReadFromJsonAsync<TriggeredPayersDto>(Json, Cancellation))!;

        HttpResponseMessage refused = await client.DeleteAsync($"/api/budgets/{year}/triggers/{s.Trigger.Id}", Cancellation);
        (await client.DeleteAsync($"/api/budgets/{year}/lines/{s.Line.Id}/triggered-payers/{payers.Id}", Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage removed = await client.DeleteAsync($"/api/budgets/{year}/triggers/{s.Trigger.Id}", Cancellation);

        await ItShouldBeRefused(refused, HttpStatusCode.Conflict, "Budget.TriggerHasEffects");
        (await refused.Content.ReadAsStringAsync(Cancellation)).ShouldContain("Remove those first.");
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Test]
    public async Task ASplitThatIsWrongOrNamesAStrangerIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);

        HttpResponseMessage wrong = await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, [new(s.Member, 60)]));
        HttpResponseMessage stranger = await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, [new(Guid.NewGuid(), 100)]));
        HttpResponseMessage noTrigger = await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(Guid.NewGuid(), [new(s.Member, 100)]));
        HttpResponseMessage noLine = await AddPayersAsync(client, year, Guid.NewGuid(), new TriggeredPayersRequest(s.Trigger.Id, [new(s.Member, 100)]));
        HttpResponseMessage noBudget = await AddPayersAsync(client, TestYears.Next(), s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, [new(s.Member, 100)]));

        await ItShouldBeRefused(wrong, HttpStatusCode.BadRequest, "Budget.InvalidPayers");
        await ItShouldBeRefused(stranger, HttpStatusCode.UnprocessableEntity, "Budget.PayerNotAMember");
        await ItShouldBeRefused(noTrigger, HttpStatusCode.NotFound, "Budget.TriggerNotFound");
        await ItShouldBeRefused(noLine, HttpStatusCode.NotFound, "Budget.LineNotFound");
        await ItShouldBeRefused(noBudget, HttpStatusCode.NotFound, "Budget.NotFound");
        (await StoredLineAsync(factory, year, s.Line.Id)).TriggeredPayerChanges.ShouldBeEmpty();
    }

    [Test]
    public async Task AShareThatIsWrongOrWouldGiveTheUnitsMoreThanAllOfTheLineIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        RentalUnitDto flat = await AddUnitAsync(client);
        RentalUnitDto cottage = await AddUnitAsync(client);
        (await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{s.Line.Id}/rental-shares", new RentalShareRequest(flat.Id, 60m, 6), Cancellation))
            .EnsureSuccessStatusCode();

        HttpResponseMessage tooMuch = await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(s.Trigger.Id, cottage.Id, 50m));
        HttpResponseMessage outOfRange = await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(s.Trigger.Id, cottage.Id, 101m));
        HttpResponseMessage noUnit = await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(s.Trigger.Id, Guid.NewGuid(), 10m));
        HttpResponseMessage noTrigger = await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(Guid.NewGuid(), cottage.Id, 10m));
        HttpResponseMessage noLine = await AddShareAsync(client, year, Guid.NewGuid(), new TriggeredRentalShareRequest(s.Trigger.Id, cottage.Id, 10m));
        HttpResponseMessage income = await AddShareAsync(client, year, (await AddIncomeLineAsync(client, year, s)).Id, new TriggeredRentalShareRequest(s.Trigger.Id, cottage.Id, 10m));

        await ItShouldBeRefused(tooMuch, HttpStatusCode.BadRequest, "Budget.InvalidRentalShare");
        await ItShouldBeRefused(outOfRange, HttpStatusCode.BadRequest, "Budget.InvalidRentalShare");
        await ItShouldBeRefused(noUnit, HttpStatusCode.UnprocessableEntity, "RentalUnit.NotFound");
        await ItShouldBeRefused(noTrigger, HttpStatusCode.NotFound, "Budget.TriggerNotFound");
        await ItShouldBeRefused(noLine, HttpStatusCode.NotFound, "Budget.LineNotFound");
        await ItShouldBeRefused(income, HttpStatusCode.UnprocessableEntity, "Budget.RentalShareNotExpense");
        (await StoredLineAsync(factory, year, s.Line.Id)).TriggeredRentalShares.ShouldBeEmpty();
    }

    [Test]
    public async Task AMoveThatWouldBreakTheHundredPercentRuleIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        RentalUnitDto flat = await AddUnitAsync(client);
        RentalUnitDto cottage = await AddUnitAsync(client);
        TriggerDto october = await AddTriggerAsync(client, year, "Cottage let", 10);
        (await client.PostAsJsonAsync($"/api/budgets/{year}/lines/{s.Line.Id}/rental-shares", new RentalShareRequest(flat.Id, 60m, 5), Cancellation))
            .EnsureSuccessStatusCode();
        (await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(s.Trigger.Id, flat.Id, 0m))).EnsureSuccessStatusCode();
        (await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(october.Id, cottage.Id, 100m))).EnsureSuccessStatusCode();

        HttpResponseMessage refused = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/triggers/{s.Trigger.Id}", new UpdateTriggerRequest(null, 12), Cancellation);

        await ItShouldBeRefused(refused, HttpStatusCode.BadRequest, "Budget.InvalidRentalShare");
    }

    [Test]
    public async Task CopyingFoldsAHappenedTriggersEffectsAndCarriesAnExpectedOnesWithTheirs()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MonthOf(year, 5));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        Guid ben = (await ProvisionAsync(factory)).Id.Value;
        RentalUnitDto unit = await AddUnitAsync(client);
        TriggerDto october = await AddTriggerAsync(client, year, "Helper leaves", 10);
        List<PayerDto> split = [new(s.Member, 30), new(ben, 70)];
        List<PayerDto> benAlone = [new(ben, 100)];
        (await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(s.Trigger.Id, split))).EnsureSuccessStatusCode();
        (await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(s.Trigger.Id, unit.Id, 30m))).EnsureSuccessStatusCode();
        (await AddPayersAsync(client, year, s.Line.Id, new TriggeredPayersRequest(october.Id, benAlone))).EnsureSuccessStatusCode();
        (await AddShareAsync(client, year, s.Line.Id, new TriggeredRentalShareRequest(october.Id, unit.Id, 50m))).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/copy",
            new CopyBudgetRequest([new CopyTriggerChoiceDto(s.Trigger.Id, true), new CopyTriggerChoiceDto(october.Id, false)]),
            Cancellation);
        Line next = await StoredOnlyLineAsync(factory, year + 1);
        Menlo.Lib.Budget.Entities.Budget nextBudget = await StoredBudgetAsync(factory, year + 1);
        PlanLineDto planned = await PlanLineAsync(client, year + 1, next.Id.Value);

        ItShouldCreateNextYear();
        ItShouldFoldTheTriggerThatHappened();
        ItShouldCarryTheOtherTriggerWithItsEffects();
        ItShouldListTheCarriedEffectsOnThePlan();

        void ItShouldCreateNextYear() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldFoldTheTriggerThatHappened() => next.ShouldSatisfyAllConditions(
            l => l.Payers.Select(p => (p.UserId.Value, p.Percent)).ShouldBe([(s.Member, 30), (ben, 70)], ignoreOrder: true),
            l => l.RentalShareFor(new RentalUnitId(unit.Id), 1, nextBudget.TriggerMonths).ShouldBe(30m),
            _ => nextBudget.Triggers.ShouldHaveSingleItem().Name.ShouldBe("Helper leaves"));

        void ItShouldCarryTheOtherTriggerWithItsEffects() => next.ShouldSatisfyAllConditions(
            l => l.TriggeredPayerChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(nextBudget.Triggers.Single().Id),
            l => l.TriggeredRentalShares.ShouldHaveSingleItem().TriggerId.ShouldBe(nextBudget.Triggers.Single().Id),
            l => l.PayersFor(10, nextBudget.TriggerMonths).ShouldHaveSingleItem().UserId.Value.ShouldBe(ben),
            l => l.RentalShareFor(new RentalUnitId(unit.Id), 10, nextBudget.TriggerMonths).ShouldBe(50m));

        void ItShouldListTheCarriedEffectsOnThePlan()
        {
            planned.TriggeredPayers.ShouldNotBeNull().ShouldHaveSingleItem();
            planned.TriggeredRentalShares.ShouldNotBeNull().ShouldHaveSingleItem();
        }
    }

    private static async Task<Menlo.Lib.Budget.Entities.Budget> StoredBudgetAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
    }

    private static async Task<Line> StoredOnlyLineAsync(PostgresTestWebApplicationFactory factory, int year) =>
        (await StoredBudgetAsync(factory, year)).Lines.Single();

    private static async Task ItShouldBeRefused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldContain(code);
    }

    private static Task<HttpResponseMessage> AddPayersAsync(HttpClient client, int year, Guid lineId, TriggeredPayersRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/triggered-payers", request, Cancellation);

    private static Task<HttpResponseMessage> AddShareAsync(HttpClient client, int year, Guid lineId, TriggeredRentalShareRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/triggered-rental-shares", request, Cancellation);

    private static async Task<RentalUnitDto> AddUnitAsync(HttpClient client)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation))!;
    }

    private static async Task<TriggerDto> AddTriggerAsync(HttpClient client, int year, string name, int month)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/triggers", new AddTriggerRequest(name, month), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation))!;
    }

    private static async Task<LineDto> AddIncomeLineAsync(HttpClient client, int year, Setup s)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(s.CategoryId, "Rent received", LineDirection.Income, LineType.Fixed, [new PayerDto(s.Member, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation))!;
    }

    private static async Task<PlanLineDto> PlanLineAsync(HttpClient client, int year, Guid lineId)
    {
        PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation))!;
        return plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId);
    }

    private static async Task<LineDto> ReadLineAsync(HttpClient client, int year, Guid lineId)
    {
        HttpResponseMessage read = await client.PatchAsJsonAsync($"/api/budgets/{year}/lines/{lineId}", new EditLineRequest(), Cancellation);
        return (await read.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation))!;
    }

    private static async Task<BudgetViewDto> GetViewAsync(HttpClient client, int year, Guid member) =>
        (await client.GetFromJsonAsync<BudgetViewDto>($"/api/budgets/{year}/views/members/{member}", Json, Cancellation))!;

    private static Task<User> ProvisionAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Trigger Effect Member");

    private sealed record Setup(LineDto Line, Guid Member, TriggerDto Trigger, Guid CategoryId);

    // A budget with a fixed expense line paid by one member, and a trigger expected in June
    private static async Task<Setup> SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await ProvisionAsync(factory);
        HttpResponseMessage lineResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(home.Id, "House help", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        lineResponse.EnsureSuccessStatusCode();
        LineDto line = (await lineResponse.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
        TriggerDto trigger = await AddTriggerAsync(client, year, "Helper starts", 6);
        return new Setup(line, member.Id.Value, trigger, home.Id);
    }

    private static async Task<Line> StoredLineAsync(PostgresTestWebApplicationFactory factory, int year, Guid lineId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets
            .AsNoTracking()
            .SingleAsync(b => b.Year == year, Cancellation);
        return budget.Lines.Single(l => l.Id.Value == lineId);
    }
}
