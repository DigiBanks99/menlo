using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>GET /api/budgets/{year}/views/rental-units/{id}</c> against a real PostgreSQL database, with the current month
/// pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class RentalViewEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ASharedLineAtThirtyPercentAndAUtilityRecoveryLineGiveTheRentalProfit()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (RentalUnitDto unit, LineDto water, LineDto recovery) = await SetUpAsync(factory, client, year);

        RentalViewDto view = await GetAsync(client, year, unit.Id);

        ItShouldNameTheUnit();
        ItShouldListTheRecoveryThenTheSharedLine();
        ItShouldHaveNoShareBeforeItStarts();
        ItShouldGiveRentalProfitFromTheMonthTheShareStarts();
        ItShouldStandThePlanInForTheActual();
        ItShouldNotJudgeAMonthThatIsNotOver();

        void ItShouldNameTheUnit() => view.ShouldSatisfyAllConditions(
            v => v.Year.ShouldBe(year),
            v => v.RentalUnitId.ShouldBe(unit.Id),
            v => v.Name.ShouldBe(unit.Name),
            v => v.Months.Count.ShouldBe(12));

        void ItShouldListTheRecoveryThenTheSharedLine() => view.Lines.Select(l => (l.LineId, l.Direction))
            .ShouldBe([(recovery.Id, "Income"), (water.Id, "Expense")]);

        void ItShouldHaveNoShareBeforeItStarts() => view.Months[4].ShouldSatisfyAllConditions(
            m => m.ExpensesPlanned.ShouldBe(0m),
            m => m.ProfitPlanned.ShouldBe(1_500m));

        void ItShouldGiveRentalProfitFromTheMonthTheShareStarts() => view.Months[5].ShouldSatisfyAllConditions(
            m => m.IncomePlanned.ShouldBe(1_500m),
            m => m.ExpensesPlanned.ShouldBe(900m),
            m => m.ProfitPlanned.ShouldBe(600m));

        void ItShouldStandThePlanInForTheActual() => view.Months[5].ShouldSatisfyAllConditions(
            m => m.ProfitActual.ShouldBe(600m),
            m => m.Variance.ShouldBe(0m));

        void ItShouldNotJudgeAMonthThatIsNotOver() => view.Months[5].ShouldSatisfyAllConditions(
            m => m.State.ShouldBe("Ahead"),
            m => m.Band.ShouldBe("NotKnown"));
    }

    [Test]
    public async Task RecordedPaymentsReplaceThePlanAndTheShareAppliesToThem()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (RentalUnitDto unit, LineDto water, LineDto recovery) = await SetUpAsync(factory, client, year);
        await RecordAsync(factory, year, water.Id, PaymentKind.ExpensePayment, 6, 4_000m);
        await RecordAsync(factory, year, recovery.Id, PaymentKind.IncomePayment, 6, 1_200m);

        RentalViewDto view = await GetAsync(client, year, unit.Id);

        view.Months[5].ShouldSatisfyAllConditions(
            m => m.IncomeActual.ShouldBe(1_200m),
            m => m.ExpensesActual.ShouldBe(1_200m),
            m => m.ProfitActual.ShouldBe(0m),
            m => m.Variance.ShouldBe(-600m));
    }

    [Test]
    public async Task ARentalUnitThatDoesNotExistAnswersNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/views/rental-units/{Guid.NewGuid()}", Cancellation);

        await ItShouldBeRefused(response, "RentalUnit.NotFound");
    }

    [Test]
    public async Task AYearWithNoBudgetAnswersNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/views/rental-units/{unit.Id}", Cancellation);

        await ItShouldBeRefused(response, "Budget.NotFound");
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffTheEndpointAnswersNotFound()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/2027/views/rental-units/{Guid.NewGuid()}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInReadsTheView()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/2027/views/rental-units/{Guid.NewGuid()}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task APreviewedProposalChangesTheUnitsShareAndProfitWithTheStoredOnesBesideAndAnUnknownProposalIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (RentalUnitDto unit, LineDto water, _) = await SetUpAsync(factory, client, year);
        HttpResponseMessage created = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest("Dearer water"), Cancellation);
        ProposalDto proposal = (await created.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/proposals/{proposal.Id}/changes",
            new StageProposalChangeRequest(ProposalChangeKind.DatedChange, water.Id, 8, 4_000m),
            Json,
            Cancellation)).EnsureSuccessStatusCode();
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        RentalViewHandlers handlers = scope.ServiceProvider.GetRequiredService<RentalViewHandlers>();

        CSharpFunctionalExtensions.Result<RentalViewDto, BudgetError> unknown = await handlers.GetAsync(year, unit.Id, Cancellation, [Guid.NewGuid()]);
        RentalViewDto previewed = (await handlers.GetAsync(year, unit.Id, Cancellation, [proposal.Id])).Value;
        RentalViewDto json = await GetAsync(client, year, unit.Id);

        unknown.Error.ShouldBeOfType<Menlo.Lib.Budget.Errors.ProposalNotFoundError>();
        previewed.Months[7].ShouldSatisfyAllConditions(
            m => m.ExpensesPlanned.ShouldBe(1_200m),
            m => m.StoredExpensesPlanned.ShouldBe(900m),
            m => m.ProfitPlanned.ShouldBe(300m),
            m => m.StoredProfitPlanned.ShouldBe(600m));
        previewed.Months[5].StoredProfitPlanned.ShouldBeNull();
        previewed.Lines.Single(l => l.LineId == water.Id).StoredPlanned.ShouldNotBeNull()[7].ShouldBe(900m);
        json.Months[7].ProfitPlanned.ShouldBe(600m);
        json.Months.ShouldAllBe(m => m.StoredProfitPlanned == null && m.StoredExpensesPlanned == null && m.StoredIncomePlanned == null);
        json.Lines.ShouldAllBe(l => l.StoredPlanned == null);
    }

    [Test]
    public async Task APreviewedRentalShareMovesTheUnitsShareAndProfit()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (RentalUnitDto unit, LineDto water, _) = await SetUpAsync(factory, client, year);
        HttpResponseMessage created = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest("Bigger share"), Cancellation);
        ProposalDto proposal = (await created.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/proposals/{proposal.Id}/changes",
            new StageProposalChangeRequest(ProposalChangeKind.RentalShareChange, water.Id, 8, Percent: 40m, RentalUnitId: unit.Id),
            Json,
            Cancellation)).EnsureSuccessStatusCode();
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        RentalViewHandlers handlers = scope.ServiceProvider.GetRequiredService<RentalViewHandlers>();

        RentalViewDto previewed = (await handlers.GetAsync(year, unit.Id, Cancellation, [proposal.Id])).Value;

        previewed.Months[6].ProfitPlanned.ShouldBe(600m);
        previewed.Months[7].ShouldSatisfyAllConditions(
            m => m.ExpensesPlanned.ShouldBe(1_200m),
            m => m.StoredExpensesPlanned.ShouldBe(900m),
            m => m.ProfitPlanned.ShouldBe(300m),
            m => m.StoredProfitPlanned.ShouldBe(600m));
    }

    private static async Task ItShouldBeRefused(HttpResponseMessage response, string code)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldContain(code);
    }

    private static async Task<RentalViewDto> GetAsync(HttpClient client, int year, Guid unitId)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/views/rental-units/{unitId}", Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<RentalViewDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<RentalUnitDto> AddUnitAsync(HttpClient client)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation))!;
    }

    // A unit, a R3,000 water line shared 30% with it from June, and R1,500 a month of utility recovery, both from May
    private static async Task<(RentalUnitDto Unit, LineDto Water, LineDto Recovery)> SetUpAsync(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Rental View Member");
        RentalUnitDto unit = await AddUnitAsync(client);

        LineDto water = await AddLineAsync(client, year, new AddLineRequest(
            home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)));
        LineDto recovery = await AddLineAsync(client, year, new AddLineRequest(
            home.Id, "Utility recovery", LineDirection.Income, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true), RentalUnitId: unit.Id));
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(5, [new LineAmountDto(water.Id, 3_000), new LineAmountDto(recovery.Id, 1_500)]),
            Cancellation)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines/{water.Id}/rental-shares", new RentalShareRequest(unit.Id, 30m, 6), Cancellation)).EnsureSuccessStatusCode();

        return (unit, water, recovery);
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, AddLineRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/lines", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task RecordAsync(
        PostgresTestWebApplicationFactory factory,
        int year,
        Guid lineId,
        PaymentKind kind,
        int month,
        decimal amount)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        UserId member = await scope.ServiceProvider.GetRequiredService<Menlo.Application.Auth.IUserContext>().Users
            .Select(user => user.Id).FirstAsync(Cancellation);
        Payment payment = Payment.Record(budget, new NewPayment(
            kind,
            new DateOnly(year, month, 14),
            Money.Create(amount, "ZAR").Value,
            member,
            null,
            [new NewPaymentSplit(new LineId(lineId), null, Money.Create(amount, "ZAR").Value)])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }
}
