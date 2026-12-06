using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>GET /api/rental-units/{id}/tax-years/{startYear}</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class RentalTaxYearEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset JanuaryOf(int year) => new(year, 1, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task WithOnlyThisYearsBudgetJanuaryAndFebruaryAreProjectedFromDecember()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (RentalUnitDto unit, _, _) = await SetUpAsync(factory, client, year, commitFrom: 5, shareFrom: 6);

        RentalTaxYearDto report = await GetAsync(client, unit.Id, year);

        ItShouldNameTheUnitAndTheTaxYear();
        ItShouldRunMarchToFebruary();
        ItShouldLabelPastMonthsActual();
        ItShouldLabelTheRestOfThisYearPlanned();
        ItShouldLabelTheNewYearProjected();
        ItShouldGiveRentalProfitInEachMonth();
        ItShouldAddUpTheTotal();

        void ItShouldNameTheUnitAndTheTaxYear() => report.ShouldSatisfyAllConditions(
            r => r.StartYear.ShouldBe(year),
            r => r.RentalUnitId.ShouldBe(unit.Id),
            r => r.Name.ShouldBe(unit.Name),
            r => r.Months.Count.ShouldBe(12));

        void ItShouldRunMarchToFebruary() => report.Months.Select(m => (m.Year, m.Month)).ShouldBe(
            [(year, 3), (year, 4), (year, 5), (year, 6), (year, 7), (year, 8), (year, 9), (year, 10), (year, 11), (year, 12), (year + 1, 1), (year + 1, 2)]);

        void ItShouldLabelPastMonthsActual() => report.Months.Take(2).ShouldAllBe(m => m.Label == "Actual");

        void ItShouldLabelTheRestOfThisYearPlanned() => report.Months.Skip(2).Take(8).ShouldAllBe(m => m.Label == "Planned");

        void ItShouldLabelTheNewYearProjected() => report.Months.Skip(10).ShouldAllBe(m => m.Label == "Projected");

        void ItShouldGiveRentalProfitInEachMonth() => report.Months.Select(m => m.Amount)
            .ShouldBe([0m, 0m, 1_500m, 600m, 600m, 600m, 600m, 600m, 600m, 600m, 600m, 600m]);

        void ItShouldAddUpTheTotal() => report.Total.ShouldBe(6_900m);
    }

    [Test]
    public async Task WithNextYearsBudgetJanuaryAndFebruaryAreItsPlan()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (RentalUnitDto unit, _, _) = await SetUpAsync(factory, client, year, commitFrom: 5, shareFrom: 6);
        (await client.PostAsync($"/api/budgets/{year}/copy", null, Cancellation)).EnsureSuccessStatusCode();

        RentalTaxYearDto report = await GetAsync(client, unit.Id, year);

        report.Months.Skip(10).ShouldSatisfyAllConditions(
            months => months.ShouldAllBe(m => m.Label == "Planned"),
            months => months.Select(m => (m.Year, m.Amount)).ShouldBe([(year + 1, 600m), (year + 1, 600m)]));
    }

    [Test]
    public async Task AYearlyChangeDueInFebruaryRaisesTheProjection()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (RentalUnitDto unit, LineDto water, _) = await SetUpAsync(factory, client, year, commitFrom: 1, shareFrom: 1);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines/{water.Id}/yearly-changes", new YearlyChangeRequest(2, 10m, null), Cancellation)).EnsureSuccessStatusCode();

        RentalTaxYearDto report = await GetAsync(client, unit.Id, year);

        // Water plans R3,300 from February, 30% of it is R990, so profit is R510 a month; the projection starts
        // from December's R3,300 and raises it again in February
        report.Months.Select(m => m.Amount).ShouldBe(
            [510m, 510m, 510m, 510m, 510m, 510m, 510m, 510m, 510m, 510m, 510m, 411m]);
    }

    [Test]
    public async Task AYearWithNoBudgetAnswersNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await client.GetAsync($"/api/rental-units/{unit.Id}/tax-years/{year}", Cancellation);

        await ItShouldBeRefused(response, "Budget.NotFound");
    }

    [Test]
    public async Task OnlyNextYearsBudgetIsNotEnoughToReport()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        RentalUnitDto unit = await AddUnitAsync(client);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year + 1), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.GetAsync($"/api/rental-units/{unit.Id}/tax-years/{year}", Cancellation);

        await ItShouldBeRefused(response, "Budget.NotFound");
    }

    [Test]
    public async Task ARentalUnitThatDoesNotExistAnswersNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.GetAsync($"/api/rental-units/{Guid.NewGuid()}/tax-years/{year}", Cancellation);

        await ItShouldBeRefused(response, "RentalUnit.NotFound");
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffTheEndpointAnswersNotFound()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync($"/api/rental-units/{Guid.NewGuid()}/tax-years/2027", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInReadsTheReport()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync($"/api/rental-units/{Guid.NewGuid()}/tax-years/2027", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task ItShouldBeRefused(HttpResponseMessage response, string code)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldContain(code);
    }

    private static async Task<RentalTaxYearDto> GetAsync(HttpClient client, Guid unitId, int startYear)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/rental-units/{unitId}/tax-years/{startYear}", Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<RentalTaxYearDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<RentalUnitDto> AddUnitAsync(HttpClient client)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation))!;
    }

    // A unit, a R3,000 water line shared 30% with it, and R1,500 a month of utility recovery
    private static async Task<(RentalUnitDto Unit, LineDto Water, LineDto Recovery)> SetUpAsync(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        int commitFrom,
        int shareFrom)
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
            displayName: "Tax Year Member");
        RentalUnitDto unit = await AddUnitAsync(client);

        LineDto water = await AddLineAsync(client, year, new AddLineRequest(
            home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)));
        LineDto recovery = await AddLineAsync(client, year, new AddLineRequest(
            home.Id, "Utility recovery", LineDirection.Income, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true), RentalUnitId: unit.Id));
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(commitFrom, [new LineAmountDto(water.Id, 3_000), new LineAmountDto(recovery.Id, 1_500)]),
            Cancellation)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines/{water.Id}/rental-shares", new RentalShareRequest(unit.Id, 30m, shareFrom), Cancellation)).EnsureSuccessStatusCode();

        return (unit, water, recovery);
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, AddLineRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/lines", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }
}
