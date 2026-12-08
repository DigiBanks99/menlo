using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>POST</c> and <c>DELETE /api/budgets/{year}/lines/{id}/seasonal-variations</c>, and year copy carrying them,
/// against a real PostgreSQL database, with the current month pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetSeasonalVariationEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberAddsASeasonalVariationAndOnlyItsMonthsAreRaised()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto power) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, power.Id, 1000m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([6, 7, 8], 25m, null));
        SeasonalVariationDto? added = await response.Content.ReadFromJsonAsync<SeasonalVariationDto>(Json, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, power.Id);

        ItShouldAnswerCreatedWithTheVariation();
        ItShouldPointToTheVariation();
        ItShouldReportTheRecalculatedMonths();
        ItShouldRaiseOnlyTheChosenMonthsInThePlan();
        ItShouldShowItInThePlan();
        ItShouldStoreTheMonthsAndTheRate();

        void ItShouldAnswerCreatedWithTheVariation() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            _ => added.ShouldNotBeNull().ShouldSatisfyAllConditions(
                a => a.LineId.ShouldBe(power.Id),
                a => a.Months.ShouldBe([6, 7, 8]),
                a => a.Percent.ShouldBe(25m),
                a => a.Amount.ShouldBeNull()));

        void ItShouldPointToTheVariation() => response.Headers.Location.ShouldBe(
            new Uri($"/api/budgets/{year}/lines/{power.Id}/seasonal-variations/{added!.Id}", UriKind.Relative));

        void ItShouldReportTheRecalculatedMonths() => added!.PlannedMonths.Select(m => (m.Month, m.Amount))
            .ShouldBe([(5, 1000m), (6, 1250m), (7, 1250m), (8, 1250m), (9, 1000m), (10, 1000m), (11, 1000m), (12, 1000m)]);

        void ItShouldRaiseOnlyTheChosenMonthsInThePlan() => plan.Categories.Single(c => c.Id == home.Id).Lines.Single().Months
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1250m, 1250m, 1250m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldShowItInThePlan() => plan.Categories.Single(c => c.Id == home.Id).Lines.Single().SeasonalVariations
            .ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(added!.Id);

        void ItShouldStoreTheMonthsAndTheRate() => stored.SeasonalVariations.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            v => v.Months.ShouldBe([6, 7, 8]),
            v => v.Percent.ShouldBe(25m),
            v => v.Amount.ShouldBeNull());
    }

    [Test]
    public async Task AnAmountIsStoredAsAnAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, power.Id, 1000m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([12, 6], null, -150m));
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, power.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        plan.Categories.Single().Lines.Single().Months
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 850m, 1000m, 1000m, 1000m, 1000m, 1000m, 850m]);
        stored.SeasonalVariations.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            v => v.Percent.ShouldBeNull(),
            v => v.Amount!.Value.Amount.ShouldBe(-150m),
            v => v.Months.ShouldBe([6, 12]));
    }

    [Test]
    public async Task ThePlanNamesTheSeasonalLayerOnlyInTheMonthsTheVariationShapes()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, power.Id, 1000m)).EnsureSuccessStatusCode();
        await AddedAsync(client, year, power.Id, new SeasonalVariationRequest([6, 7], 10m, null));

        PlanDto plan = await GetPlanAsync(client, year);
        IReadOnlyList<PlanMonthDto> layers = plan.Categories.Single().Lines.Single().MonthLayers.ShouldNotBeNull();

        layers.Where(m => m.Layers.Contains("SeasonalVariation")).Select(m => m.Month).ShouldBe([6, 7]);
        layers.Single(m => m.Month == 5).Layers.ShouldBe(["Baseline"]);
        layers.Single(m => m.Month == 8).Layers.ShouldBe(["Baseline"]);
        layers.Single(m => m.Month == 6).Layers.ShouldBe(["Baseline", "SeasonalVariation"]);
        layers.Single(m => m.Month == 2).Layers.ShouldBeEmpty(); // before the commit
    }

    [Test]
    public async Task AnOverrideStaysOnTopOfASeasonalVariation()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, power.Id, 1000m)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{power.Id}/overrides/6", new OverrideRequest(5m), Cancellation))
            .EnsureSuccessStatusCode();

        await AddedAsync(client, year, power.Id, new SeasonalVariationRequest([6, 7], 10m, null));
        PlanDto plan = await GetPlanAsync(client, year);

        PlanLineDto line = plan.Categories.Single().Lines.Single();
        line.Months[5].ShouldBe(5m);
        line.Months[6].ShouldBe(1100m);
        line.MonthLayers!.Single(m => m.Month == 6).ShouldSatisfyAllConditions(
            m => m.Layers.ShouldBe(["Baseline", "SeasonalVariation", "Override"]),
            m => m.CalculatedAmount.ShouldBe(1100m));
    }

    [Test]
    public async Task RemovingASeasonalVariationRecalculatesFromTheCurrentMonthOnly()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, power.Id, 1000m)).EnsureSuccessStatusCode();
        SeasonalVariationDto added = await AddedAsync(client, year, power.Id, new SeasonalVariationRequest([5, 6], 10m, null));

        HttpResponseMessage response = await RemoveAsync(client, year, power.Id, added.Id);
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, power.Id);

        ItShouldAnswerNoContent();
        ItShouldLeaveOutTheRise();
        ItShouldNoLongerNameTheLayer();
        ItShouldForgetTheVariation();

        void ItShouldAnswerNoContent() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldLeaveOutTheRise() => plan.Categories.Single().Lines.Single().Months
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldNoLongerNameTheLayer() => plan.Categories.Single().Lines.Single().MonthLayers!
            .SelectMany(m => m.Layers).ShouldNotContain("SeasonalVariation");

        void ItShouldForgetTheVariation() => stored.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public async Task AVariationNamingSomeFrozenMonthsIsAddedForItsOpenMonthsAndFrozenMonthsKeepTheirAmounts()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient januaryClient = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(january, januaryClient, year);
        (await CommitAsync(januaryClient, year, 1, power.Id, 1000m)).EnsureSuccessStatusCode();

        // The same budget, four months later: January to April are frozen
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        // March is frozen (it is May), June is open
        HttpResponseMessage response = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([3, 6], 10m, null));
        PlanDto plan = await GetPlanAsync(client, year);
        PlanLineDto line = plan.Categories.Single().Lines.Single();

        ItShouldBeAdded();
        ItShouldLeaveTheFrozenMonthAlone();
        ItShouldRaiseTheOpenMonth();
        ItShouldNotNameTheLayerInTheFrozenMonth();

        void ItShouldBeAdded() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldLeaveTheFrozenMonthAlone() => line.Months[2].ShouldBe(1000m);

        void ItShouldRaiseTheOpenMonth() => line.Months[5].ShouldBe(1100m);

        void ItShouldNotNameTheLayerInTheFrozenMonth() => line.MonthLayers!.Where(m => m.Layers.Contains("SeasonalVariation"))
            .Select(m => m.Month).ShouldBe([6]);
    }

    [Test]
    public async Task AVariationWhoseMonthsAreAllFrozenIsRefusedWith422AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient januaryClient = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(january, januaryClient, year);
        (await CommitAsync(januaryClient, year, 1, power.Id, 1000m)).EnsureSuccessStatusCode();

        // The same budget, four months later: January to April are frozen
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([2, 4], 10m, null));
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Line stored = await StoredLineAsync(factory, year, power.Id);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.SeasonalVariationMonthsFrozen");

        void ItShouldChangeNothing() => stored.ShouldSatisfyAllConditions(
            l => l.SeasonalVariations.ShouldBeEmpty(),
            l => l.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 1000m));
    }

    [Test]
    public async Task AnInvalidSeasonalVariationIsRefusedWith400AndStoresNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage neither = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([6], null, null));
        HttpResponseMessage both = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([6], 10m, 100m));
        HttpResponseMessage badMonth = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([6, 13], 10m, null));
        HttpResponseMessage zeroMonth = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([0], 10m, null));
        HttpResponseMessage noMonths = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([], 10m, null));
        HttpResponseMessage twice = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([6, 6], 10m, null));
        HttpResponseMessage belowMinusHundred = await AddAsync(client, year, power.Id, new SeasonalVariationRequest([6], -101m, null));
        HttpResponseMessage missingMonths = await client.PostAsync(
            $"/api/budgets/{year}/lines/{power.Id}/seasonal-variations",
            new StringContent("""{"percent":10}""", Encoding.UTF8, "application/json"),
            Cancellation);
        Line stored = await StoredLineAsync(factory, year, power.Id);

        new[] { neither, both, badMonth, zeroMonth, noMonths, twice, belowMinusHundred, missingMonths }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);
        stored.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public async Task AnInvalidBodyThatCannotBeBoundIsRefusedWith400()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage notJson = await client.PostAsync(
            $"/api/budgets/{year}/lines/{power.Id}/seasonal-variations",
            new StringContent("{", Encoding.UTF8, "application/json"),
            Cancellation);
        HttpResponseMessage wrongType = await client.PostAsync(
            $"/api/budgets/{year}/lines/{power.Id}/seasonal-variations",
            new StringContent("""{"months":"june","percent":10}""", Encoding.UTF8, "application/json"),
            Cancellation);
        Line stored = await StoredLineAsync(factory, year, power.Id);

        new[] { notJson, wrongType }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);
        stored.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public async Task AnEventLineHasNothingToVaryAndIsRefusedWith400()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, _) = await SetUpHomeAsync(factory, client, year);
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Seasonal Event Member");
        LineDto service = await AddLineAsync(client, year, home, member, "Car service", LineType.Event);

        HttpResponseMessage response = await AddAsync(client, year, service.Id, new SeasonalVariationRequest([6], 10m, null));
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Line stored = await StoredLineAsync(factory, year, service.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidSeasonalVariation");
        stored.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public async Task AMissingBudgetLineOrSeasonalVariationAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        SeasonalVariationRequest request = new([6], 10m, null);

        HttpResponseMessage noBudget = await AddAsync(client, TestYears.Next(), power.Id, request);
        HttpResponseMessage unknownLine = await AddAsync(client, year, Guid.NewGuid(), request);
        HttpResponseMessage removeNoBudget = await RemoveAsync(client, TestYears.Next(), power.Id, Guid.NewGuid());
        HttpResponseMessage removeUnknownLine = await RemoveAsync(client, year, Guid.NewGuid(), Guid.NewGuid());
        HttpResponseMessage removeUnknownVariation = await RemoveAsync(client, year, power.Id, Guid.NewGuid());

        new[] { noBudget, unknownLine, removeNoBudget, removeUnknownLine, removeUnknownVariation }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task RemovingTheSameVariationTwiceAnswers404TheSecondTimeAndLeavesTheOthersAlone()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, power.Id, 1000m)).EnsureSuccessStatusCode();
        SeasonalVariationDto summer = await AddedAsync(client, year, power.Id, new SeasonalVariationRequest([6], 10m, null));
        await AddedAsync(client, year, power.Id, new SeasonalVariationRequest([12], 20m, null));

        HttpResponseMessage first = await RemoveAsync(client, year, power.Id, summer.Id);
        HttpResponseMessage second = await RemoveAsync(client, year, power.Id, summer.Id);
        PlanLineDto line = (await GetPlanAsync(client, year)).Categories.Single().Lines.Single();

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        second.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        line.Months[5].ShouldBe(1000m);
        line.Months[11].ShouldBe(1200m);
    }

    [Test]
    public async Task AVariationOnAnotherYearsLineIsNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        int otherYear = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(otherYear), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await AddAsync(client, otherYear, power.Id, new SeasonalVariationRequest([6], 10m, null));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task YearCopyCarriesTheSeasonalVariationInTheSameMonthsAtTheSameRate()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto power) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 1, power.Id, 1000m)).EnsureSuccessStatusCode();
        await AddedAsync(client, year, power.Id, new SeasonalVariationRequest([6, 7, 12], 25m, null));

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        PlanDto thisYear = await GetPlanAsync(client, year);
        PlanDto nextYear = await GetPlanAsync(client, year + 1);
        PlanLineDto copy = nextYear.Categories.Single().Lines.Single();
        Line stored = await StoredLineAsync(factory, year + 1, copy.Id);

        ItShouldCopyTheBudget();
        ItShouldStartNextYearAtTheBaselineAndRaiseTheSameMonthsAgain();
        ItShouldNameTheLayerInTheSameMonths();
        ItShouldStoreItsOwnVariation();
        ItShouldLeaveThisYearAsItWas();

        void ItShouldCopyTheBudget() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldStartNextYearAtTheBaselineAndRaiseTheSameMonthsAgain() => copy.Months
            .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1250m, 1250m, 1000m, 1000m, 1000m, 1000m, 1250m]);

        void ItShouldNameTheLayerInTheSameMonths() => copy.MonthLayers!.Where(m => m.Layers.Contains("SeasonalVariation"))
            .Select(m => m.Month).ShouldBe([6, 7, 12]);

        void ItShouldStoreItsOwnVariation() => stored.SeasonalVariations.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            v => v.Months.ShouldBe([6, 7, 12]),
            v => v.Percent.ShouldBe(25m),
            v => v.Id.Value.ShouldNotBe(thisYear.Categories.Single().Lines.Single().SeasonalVariations!.Single().Id));

        void ItShouldLeaveThisYearAsItWas() => thisYear.Categories.Single().Lines.Single().Months
            .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1250m, 1250m, 1000m, 1000m, 1000m, 1000m, 1250m]);
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffBothEndpointsAnswer404EvenForABodyThatCannotBeBound()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid line = Guid.NewGuid();

        HttpResponseMessage add = await AddAsync(client, 2027, line, new SeasonalVariationRequest([6], 10m, null));
        HttpResponseMessage unbindable = await client.PostAsync(
            $"/api/budgets/2027/lines/{line}/seasonal-variations",
            new StringContent("{", Encoding.UTF8, "application/json"),
            Cancellation);
        HttpResponseMessage remove = await RemoveAsync(client, 2027, line, Guid.NewGuid());

        new[] { add, unbindable, remove }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInIsTurnedAway()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid line = Guid.NewGuid();

        HttpResponseMessage add = await AddAsync(client, 2027, line, new SeasonalVariationRequest([6], 10m, null));
        HttpResponseMessage remove = await RemoveAsync(client, 2027, line, Guid.NewGuid());

        new[] { add, remove }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Unauthorized);
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int year, Guid lineId, SeasonalVariationRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/seasonal-variations", request, Cancellation);

    private static Task<HttpResponseMessage> RemoveAsync(HttpClient client, int year, Guid lineId, Guid variationId) =>
        client.DeleteAsync($"/api/budgets/{year}/lines/{lineId}/seasonal-variations/{variationId}", Cancellation);

    private static async Task<SeasonalVariationDto> AddedAsync(HttpClient client, int year, Guid lineId, SeasonalVariationRequest request)
    {
        HttpResponseMessage response = await AddAsync(client, year, lineId, request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SeasonalVariationDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<(CategoryDto Home, LineDto Power)> SetUpHomeAsync(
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
            displayName: "Seasonal Variation Member");

        return (home, await AddLineAsync(client, year, home, member, "Electricity", LineType.Fixed));
    }

    private static async Task<LineDto> AddLineAsync(
        HttpClient client,
        int year,
        CategoryDto category,
        User payer,
        string name,
        LineType lineType)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                category.Id,
                name,
                LineDirection.Expense,
                lineType,
                [new PayerDto(payer.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> CommitAsync(HttpClient client, int year, int fromMonth, Guid lineId, decimal amount) =>
        client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(fromMonth, [new LineAmountDto(lineId, amount)]),
            Cancellation);

    private static async Task<PlanDto> GetPlanAsync(HttpClient client, int year)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/plan", Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation)).ShouldNotBeNull();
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
