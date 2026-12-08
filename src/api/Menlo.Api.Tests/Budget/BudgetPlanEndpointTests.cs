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
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>POST /api/budgets/{year}/commits</c>, <c>PUT</c> and <c>DELETE /api/budgets/{year}/lines/{id}/overrides/{month}</c>
/// and <c>GET /api/budgets/{year}/plan</c> against a real PostgreSQL database, with the current month pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPlanEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberCommitsAmountsFromTheCurrentMonthAndReadsThePlan()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, LineDto rates) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage response = await CommitAsync(client, year, 5, (water.Id, 2200m), (rates.Id, 900m));
        CommitDto? committed = await response.Content.ReadFromJsonAsync<CommitDto>(Json, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);

        ItShouldAnswerWithTheRecalculatedMonths();
        ItShouldShowTheLinesPlannedAmountsInThePlan();
        ItShouldShowTheCategoryAsSetUp();

        void ItShouldAnswerWithTheRecalculatedMonths() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => committed.ShouldNotBeNull().FromMonth.ShouldBe(5),
            _ => committed!.Lines.Select(l => l.LineId).ShouldBe([water.Id, rates.Id], ignoreOrder: true),
            _ => committed!.Lines.ShouldAllBe(l => l.Months.Count == 8 && l.Months[0].Month == 5));

        void ItShouldShowTheLinesPlannedAmountsInThePlan()
        {
            PlanLineDto line = plan.Categories.Single(c => c.Id == home.Id).Lines.Single(l => l.Id == water.Id);
            line.Months.ShouldBe([0m, 0m, 0m, 0m, 2200m, 2200m, 2200m, 2200m, 2200m, 2200m, 2200m, 2200m]);
            line.Total.ShouldBe(17600m);
        }

        void ItShouldShowTheCategoryAsSetUp() => plan.Categories.Single(c => c.Id == home.Id).IsSetUp.ShouldBeTrue();
    }

    [Test]
    public async Task OnlyTheCommittedCategoryIsSetUpAndItStaysSetUpWhenItGainsALine()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(factory, client, year);
        HttpResponseMessage schoolResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("School"), Cancellation);
        schoolResponse.EnsureSuccessStatusCode();
        CategoryDto school = (await schoolResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        PlanDto beforeCommit = await GetPlanAsync(client, year);

        (await CommitAsync(client, year, 5, (water.Id, 500m))).EnsureSuccessStatusCode();
        PlanDto afterCommit = await GetPlanAsync(client, year);
        User payer = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Payer");
        await AddLineAsync(client, year, home, payer, "Electricity");
        PlanDto afterNewLine = await GetPlanAsync(client, year);

        ItShouldStartWithNoCategorySetUp();
        ItShouldMarkOnlyTheCommittedCategory();
        ItShouldKeepItSetUpWhenItGainsALine();

        void ItShouldStartWithNoCategorySetUp() => beforeCommit.Categories.ShouldAllBe(c => !c.IsSetUp);

        void ItShouldMarkOnlyTheCommittedCategory() => SetUp(afterCommit).ShouldBe(
            new Dictionary<Guid, bool> { [home.Id] = true, [school.Id] = false });

        void ItShouldKeepItSetUpWhenItGainsALine() => SetUp(afterNewLine).ShouldBe(
            new Dictionary<Guid, bool> { [home.Id] = true, [school.Id] = false });

        static Dictionary<Guid, bool> SetUp(PlanDto plan) => plan.Categories.ToDictionary(c => c.Id, c => c.IsSetUp);
    }

    [Test]
    public async Task ALaterCommitLeavesFrozenMonthsAlone()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient early = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(january, early, year);
        (await CommitAsync(early, year, 1, (water.Id, 1000m))).EnsureSuccessStatusCode();

        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient later = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await CommitAsync(later, year, 6, (water.Id, 1500m))).EnsureSuccessStatusCode();
        PlanDto plan = await GetPlanAsync(later, year);

        ItShouldKeepJanuaryToMayAsTheyWere();
        ItShouldPlanJuneOnwardsAtTheNewAmount();

        void ItShouldKeepJanuaryToMayAsTheyWere() => Months(plan, home, water).Take(5).ShouldAllBe(a => a == 1000m);

        void ItShouldPlanJuneOnwardsAtTheNewAmount() => Months(plan, home, water).Skip(5).ShouldAllBe(a => a == 1500m);
    }

    [Test]
    public async Task ACommitFromBeforeTheCurrentMonthIsRefusedWith422AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage response = await CommitAsync(client, year, 4, (water.Id, 100m));
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        PlanDto plan = await GetPlanAsync(client, year);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CommitMonthFrozen");

        void ItShouldChangeNothing() => plan.Categories.Single(c => c.Id == home.Id).ShouldSatisfyAllConditions(
            c => c.IsSetUp.ShouldBeFalse(),
            c => Months(plan, home, water).ShouldAllBe(a => a == 0m));
    }

    [Test]
    public async Task ACommitIsRefusedForALineTheBudgetDoesNotHaveAMonthOutsideTheYearOrANegativeAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage unknownLine = await CommitAsync(client, year, 5, (Guid.NewGuid(), 1m));
        HttpResponseMessage badMonth = await CommitAsync(client, year, 13, (water.Id, 1m));
        HttpResponseMessage negative = await CommitAsync(client, year, 5, (water.Id, -1m));
        HttpResponseMessage repeated = await CommitAsync(client, year, 5, (water.Id, 1m), (water.Id, 2m));

        ItShouldRefuseEachOfThem();

        void ItShouldRefuseEachOfThem() => new[] { unknownLine.StatusCode, badMonth.StatusCode, negative.StatusCode, repeated.StatusCode }
            .ShouldBe([HttpStatusCode.UnprocessableEntity, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest]);
    }

    [Test]
    public async Task AnAmountWithMoreThanTwoDecimalsOrAboveTheStoredMaximumIsRefusedWith400AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage threeDecimals = await CommitAsync(client, year, 5, (water.Id, 100.005m));
        HttpResponseMessage tooLarge = await CommitAsync(client, year, 5, (water.Id, 1e20m));
        PlanDto plan = await GetPlanAsync(client, year);

        ItShouldRefuseBothWith400();
        ItShouldChangeNothing();

        void ItShouldRefuseBothWith400() => new[] { threeDecimals.StatusCode, tooLarge.StatusCode }
            .ShouldAllBe(s => s == HttpStatusCode.BadRequest);

        void ItShouldChangeNothing() => Months(plan, home, water).ShouldAllBe(a => a == 0m);
    }

    [Test]
    public async Task ThePlanReportsEachMonthsLayersAndAnOverridesCalculatedAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, LineDto rates) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 1000m))).EnsureSuccessStatusCode();
        (await OverrideAsync(client, year, water.Id, 8, 2500m)).EnsureSuccessStatusCode();

        PlanDto plan = await GetPlanAsync(client, year);
        PlanLineDto line = plan.Categories.Single(c => c.Id == home.Id).Lines.Single(l => l.Id == water.Id);
        PlanLineDto untouched = plan.Categories.Single(c => c.Id == home.Id).Lines.Single(l => l.Id == rates.Id);

        ItShouldReportTwelveMonths();
        ItShouldNameTheBaselineFromMay();
        ItShouldNameTheOverrideAndKeepTheCalculatedAmountBeneathIt();
        ItShouldReportNoLayersForALineNothingHasPlanned();

        void ItShouldReportTwelveMonths() => line.MonthLayers.ShouldNotBeNull().Select(m => m.Month).ShouldBe(Enumerable.Range(1, 12));

        void ItShouldNameTheBaselineFromMay() => line.MonthLayers!.ShouldSatisfyAllConditions(
            m => m[3].Layers.ShouldBeEmpty(),
            m => m[4].Layers.ShouldBe(["Baseline"]),
            m => m[4].CalculatedAmount.ShouldBeNull(),
            m => m[9].Layers.ShouldBe(["Baseline"]));

        void ItShouldNameTheOverrideAndKeepTheCalculatedAmountBeneathIt() => line.MonthLayers![7].ShouldSatisfyAllConditions(
            m => m.Layers.ShouldBe(["Baseline", "Override"]),
            m => m.CalculatedAmount.ShouldBe(1000m),
            _ => line.Months[7].ShouldBe(2500m));

        void ItShouldReportNoLayersForALineNothingHasPlanned() => untouched.MonthLayers.ShouldNotBeNull()
            .ShouldAllBe(m => m.Layers.Count == 0 && m.CalculatedAmount == null);
    }

    [Test]
    public async Task RemovingAnOverrideTakesItsLayerAndCalculatedAmountOutOfThePlan()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 1000m))).EnsureSuccessStatusCode();
        (await OverrideAsync(client, year, water.Id, 8, 2500m)).EnsureSuccessStatusCode();
        (await RemoveOverrideAsync(client, year, water.Id, 8)).EnsureSuccessStatusCode();

        PlanDto plan = await GetPlanAsync(client, year);
        PlanMonthDto august = plan.Categories.Single(c => c.Id == home.Id).Lines.Single(l => l.Id == water.Id).MonthLayers.ShouldNotBeNull()[7];

        ItShouldBeBackToTheBaseline();

        void ItShouldBeBackToTheBaseline() => august.ShouldSatisfyAllConditions(
            m => m.Layers.ShouldBe(["Baseline"]),
            m => m.CalculatedAmount.ShouldBeNull());
    }

    [Test]
    public async Task ARefusedOverrideLeavesTheLayersInThePlanUnchanged()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 1000m))).EnsureSuccessStatusCode();

        HttpResponseMessage frozen = await OverrideAsync(client, year, water.Id, 3, 10m);
        HttpResponseMessage negative = await OverrideAsync(client, year, water.Id, 8, -1m);
        PlanDto plan = await GetPlanAsync(client, year);
        PlanLineDto line = plan.Categories.Single(c => c.Id == home.Id).Lines.Single(l => l.Id == water.Id);

        ItShouldRefuseBoth();
        ItShouldReportNoOverrideLayer();

        void ItShouldRefuseBoth() => new[] { frozen.StatusCode, negative.StatusCode }
            .ShouldBe([HttpStatusCode.UnprocessableEntity, HttpStatusCode.BadRequest]);

        void ItShouldReportNoOverrideLayer() => line.MonthLayers.ShouldNotBeNull()
            .ShouldAllBe(m => !m.Layers.Contains("Override") && m.CalculatedAmount == null);
    }

    [Test]
    public async Task AYearWithoutABudgetAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage commit = await CommitAsync(client, year, 5);
        HttpResponseMessage plan = await client.GetAsync($"/api/budgets/{year}/plan", Cancellation);

        ItShouldNotFindIt();

        void ItShouldNotFindIt() => new[] { commit.StatusCode, plan.StatusCode }.ShouldAllBe(s => s == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffTheEndpointsAnswer404()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage commit = await CommitAsync(client, 2027, 5);
        HttpResponseMessage plan = await client.GetAsync("/api/budgets/2027/plan", Cancellation);

        ItShouldNotFindThem();

        void ItShouldNotFindThem() => new[] { commit.StatusCode, plan.StatusCode }.ShouldAllBe(s => s == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task ACommitStoresItsDatedChangesAndPlannedAmountsTogether()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water, _) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 7, (water.Id, 300m))).EnsureSuccessStatusCode();
        (await CommitAsync(client, year, 7, (water.Id, 350m))).EnsureSuccessStatusCode();

        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldHoldOneChangeForTheMonth();
        ItShouldHoldThePlannedAmountsFromTheCurrentMonth();

        void ItShouldHoldOneChangeForTheMonth() => stored.Changes.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(c => c.Month.ShouldBe(7), c => c.Amount.Amount.ShouldBe(350m));

        void ItShouldHoldThePlannedAmountsFromTheCurrentMonth() => stored.PlannedAmounts
            .OrderBy(p => p.Month).Select(p => (p.Month, p.Amount.Amount))
            .ShouldBe([(5, 0m), (6, 0m), (7, 350m), (8, 350m), (9, 350m), (10, 350m), (11, 350m), (12, 350m)]);
    }

    [Test]
    public async Task AMemberOverridesOneMonthAndItSurvivesALaterCommit()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 1000m))).EnsureSuccessStatusCode();

        HttpResponseMessage response = await OverrideAsync(client, year, water.Id, 8, 2500m);
        OverrideDto? overridden = await response.Content.ReadFromJsonAsync<OverrideDto>(Json, Cancellation);
        (await CommitAsync(client, year, 6, (water.Id, 1200m))).EnsureSuccessStatusCode();
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldAnswerWithTheOverrideAndTheCalculatedAmount();
        ItShouldKeepTheOverrideThroughTheLaterCommit();
        ItShouldStoreTheOverrideAndTheCalculatedAmountBeneathIt();

        void ItShouldAnswerWithTheOverrideAndTheCalculatedAmount() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => overridden.ShouldBe(new OverrideDto(water.Id, 8, 2500m, 1000m)));

        void ItShouldKeepTheOverrideThroughTheLaterCommit() => Months(plan, home, water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1200m, 1200m, 2500m, 1200m, 1200m, 1200m, 1200m]);

        void ItShouldStoreTheOverrideAndTheCalculatedAmountBeneathIt() => stored.ShouldSatisfyAllConditions(
            l => l.Overrides.ShouldHaveSingleItem().Month.ShouldBe(8),
            l => l.PlannedAmounts.Single(p => p.Month == 8).CalculatedAmount.Amount.ShouldBe(1200m));
    }

    [Test]
    public async Task AnOverrideBeforeTheCurrentMonthIsRefusedWith422AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage response = await OverrideAsync(client, year, water.Id, 4, 100m);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.OverrideMonthFrozen");

        void ItShouldChangeNothing() => stored.ShouldSatisfyAllConditions(
            l => l.Overrides.ShouldBeEmpty(),
            l => l.PlannedAmounts.ShouldBeEmpty());
    }

    [Test]
    public async Task AnOverrideIsRefusedForAMissingBudgetOrLineAMonthOutsideTheYearOrANegativeAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage noBudget = await OverrideAsync(client, TestYears.Next(), water.Id, 6, 1m);
        HttpResponseMessage unknownLine = await OverrideAsync(client, year, Guid.NewGuid(), 6, 1m);
        HttpResponseMessage badMonth = await OverrideAsync(client, year, water.Id, 13, 1m);
        HttpResponseMessage negative = await OverrideAsync(client, year, water.Id, 6, -1m);

        ItShouldRefuseEachOfThem();

        void ItShouldRefuseEachOfThem() => new[] { noBudget.StatusCode, unknownLine.StatusCode, badMonth.StatusCode, negative.StatusCode }
            .ShouldBe([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest]);
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffOverridingAnswers404()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await OverrideAsync(client, 2027, Guid.NewGuid(), 6, 1m);

        ItShouldNotFindIt();

        void ItShouldNotFindIt() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task AMemberRemovesAnOverrideAndTheMonthPlansTheLatestCalculationAgain()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 1000m))).EnsureSuccessStatusCode();
        (await OverrideAsync(client, year, water.Id, 8, 2500m)).EnsureSuccessStatusCode();
        (await OverrideAsync(client, year, water.Id, 10, 300m)).EnsureSuccessStatusCode();
        (await CommitAsync(client, year, 6, (water.Id, 1200m))).EnsureSuccessStatusCode();

        HttpResponseMessage response = await RemoveOverrideAsync(client, year, water.Id, 8);
        string body = await response.Content.ReadAsStringAsync(Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldAnswerWithNoContent();
        ItShouldPlanTheCalculatedAmountInAugustAndKeepOctobersOverride();
        ItShouldDeleteTheStoredOverrideAndRestoreThePlannedAmount();

        void ItShouldAnswerWithNoContent() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            _ => body.ShouldBeEmpty());

        void ItShouldPlanTheCalculatedAmountInAugustAndKeepOctobersOverride() => Months(plan, home, water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1200m, 1200m, 1200m, 1200m, 300m, 1200m, 1200m]);

        void ItShouldDeleteTheStoredOverrideAndRestoreThePlannedAmount() => stored.ShouldSatisfyAllConditions(
            l => l.Overrides.ShouldHaveSingleItem().Month.ShouldBe(10),
            l => l.PlannedAmounts.Single(p => p.Month == 8).Amount.Amount.ShouldBe(1200m),
            l => l.PlannedAmounts.Single(p => p.Month == 8).CalculatedAmount.Amount.ShouldBe(1200m));
    }

    [Test]
    public async Task RemovingAnOverrideOnAFrozenMonthIsRefusedWith422AndKeepsIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory march = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 3, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient marchClient = await march.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water, _) = await SetUpHomeAsync(march, marchClient, year);
        (await CommitAsync(marchClient, year, 3, (water.Id, 100m))).EnsureSuccessStatusCode();
        (await OverrideAsync(marchClient, year, water.Id, 3, 250m)).EnsureSuccessStatusCode();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient mayClient = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await RemoveOverrideAsync(mayClient, year, water.Id, 3);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Line stored = await StoredLineAsync(may, year, water.Id);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldKeepTheOverrideAndWhatMarchPlans();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.OverrideMonthFrozen");

        void ItShouldKeepTheOverrideAndWhatMarchPlans() => stored.ShouldSatisfyAllConditions(
            l => l.Overrides.ShouldHaveSingleItem().Amount.Amount.ShouldBe(250m),
            l => l.PlannedAmounts.Single(p => p.Month == 3).Amount.Amount.ShouldBe(250m));
    }

    [Test]
    public async Task RemovingAnOverrideTwiceAnswers404TheSecondTime()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water, _) = await SetUpHomeAsync(factory, client, year);
        (await OverrideAsync(client, year, water.Id, 6, 300m)).EnsureSuccessStatusCode();

        HttpResponseMessage first = await RemoveOverrideAsync(client, year, water.Id, 6);
        HttpResponseMessage second = await RemoveOverrideAsync(client, year, water.Id, 6);
        using JsonDocument problem = JsonDocument.Parse(await second.Content.ReadAsStringAsync(Cancellation));

        ItShouldRemoveItOnce();
        ItShouldSayThereIsNoOverrideTheSecondTime();

        void ItShouldRemoveItOnce() => first.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldSayThereIsNoOverrideTheSecondTime() => second.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.OverrideNotFound"));
    }

    [Test]
    public async Task RemovingAnOverrideIsRefusedForAMissingBudgetOrLineOrAMonthOutsideTheYear()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water, LineDto rates) = await SetUpHomeAsync(factory, client, year);
        (await OverrideAsync(client, year, rates.Id, 6, 300m)).EnsureSuccessStatusCode();

        HttpResponseMessage noBudget = await RemoveOverrideAsync(client, TestYears.Next(), water.Id, 6);
        HttpResponseMessage unknownLine = await RemoveOverrideAsync(client, year, Guid.NewGuid(), 6);
        HttpResponseMessage otherLinesOverride = await RemoveOverrideAsync(client, year, water.Id, 6);
        HttpResponseMessage zero = await RemoveOverrideAsync(client, year, water.Id, 0);
        HttpResponseMessage thirteen = await RemoveOverrideAsync(client, year, water.Id, 13);
        HttpResponseMessage[] responses = [noBudget, unknownLine, otherLinesOverride, zero, thirteen];
        string?[] codes = await Task.WhenAll(responses.Select(CodeOfAsync));
        Line storedRates = await StoredLineAsync(factory, year, rates.Id);

        ItShouldRefuseEachOfThem();
        ItShouldSayWhyForEach();
        ItShouldKeepTheOtherLinesOverride();

        void ItShouldRefuseEachOfThem() => responses.Select(r => r.StatusCode).ShouldBe([
            HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound,
            HttpStatusCode.BadRequest, HttpStatusCode.BadRequest
        ]);

        void ItShouldSayWhyForEach() => codes.ShouldBe([
            "Budget.NotFound", "Budget.LineNotFound", "Budget.OverrideNotFound",
            "Budget.InvalidMonth", "Budget.InvalidMonth"
        ]);

        void ItShouldKeepTheOtherLinesOverride() => storedRates.Overrides.ShouldHaveSingleItem().Month.ShouldBe(6);
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffRemovingAnOverrideAnswers404()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await RemoveOverrideAsync(client, 2027, Guid.NewGuid(), 6);

        ItShouldNotFindIt();

        void ItShouldNotFindIt() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static decimal[] Months(PlanDto plan, CategoryDto category, LineDto line) =>
        [.. plan.Categories.Single(c => c.Id == category.Id).Lines.Single(l => l.Id == line.Id).Months];

    private async Task<(CategoryDto Home, LineDto Water, LineDto Rates)> SetUpHomeAsync(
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
            displayName: "Budget Test Member");

        return (home, await AddLineAsync(client, year, home, member, "Water"), await AddLineAsync(client, year, home, member, "Rates"));
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, CategoryDto category, User payer, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                category.Id,
                name,
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(payer.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> CommitAsync(
        HttpClient client,
        int year,
        int fromMonth,
        params (Guid LineId, decimal Amount)[] changes) =>
        client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(fromMonth, [.. changes.Select(c => new LineAmountDto(c.LineId, c.Amount))]),
            Cancellation);

    private static Task<HttpResponseMessage> OverrideAsync(HttpClient client, int year, Guid lineId, int month, decimal amount) =>
        client.PutAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/overrides/{month}", new OverrideRequest(amount), Cancellation);

    private static Task<HttpResponseMessage> RemoveOverrideAsync(HttpClient client, int year, Guid lineId, int month) =>
        client.DeleteAsync($"/api/budgets/{year}/lines/{lineId}/overrides/{month}", Cancellation);

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return problem.RootElement.GetProperty("code").GetString();
    }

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
