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
/// <c>PUT</c> and <c>DELETE /api/budgets/{year}/lines/{id}/event-amounts/{month}</c> against a real PostgreSQL database,
/// with the current month pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetEventAmountEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberGivesAnEventLineAmountsInChosenMonthsAndTheOthersPlanR0()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto service, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage september = await SetAsync(client, year, service.Id, 9, 2400m);
        EventAmountDto? answer = await september.Content.ReadFromJsonAsync<EventAmountDto>(Json, Cancellation);
        (await SetAsync(client, year, service.Id, 12, 800m)).EnsureSuccessStatusCode();
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, service.Id);

        ItShouldAnswerWithTheMonthsAmount();
        ItShouldPlanTheChosenMonthsAndR0Elsewhere();
        ItShouldStoreBothAmounts();

        void ItShouldAnswerWithTheMonthsAmount() => september.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => answer.ShouldBe(new EventAmountDto(service.Id, 9, 2400m)));

        void ItShouldPlanTheChosenMonthsAndR0Elsewhere() => Months(plan, home, service)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 800m]);

        void ItShouldStoreBothAmounts() => stored.EventAmounts
            .Select(e => (e.Month, e.Amount.Amount))
            .Order()
            .ShouldBe([(9, 2400m), (12, 800m)]);
    }

    [Test]
    public async Task ThePlanReportsTheEventLayerOnlyInMonthsWithAnAmountAndNoBaseline()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto service, _) = await SetUpHomeAsync(factory, client, year);
        (await SetAsync(client, year, service.Id, 9, 2400m)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync(
            $"/api/budgets/{year}/lines/{service.Id}/overrides/9", new OverrideRequest(3000m), Cancellation)).EnsureSuccessStatusCode();

        PlanDto plan = await GetPlanAsync(client, year);
        IReadOnlyList<PlanMonthDto> layers = plan.Categories.Single(c => c.Id == home.Id).Lines.Single(l => l.Id == service.Id)
            .MonthLayers.ShouldNotBeNull();

        ItShouldNameTheEventAndOverrideInSeptember();
        ItShouldReportNothingInOtherMonths();

        void ItShouldNameTheEventAndOverrideInSeptember() => layers[8].ShouldSatisfyAllConditions(
            m => m.Layers.ShouldBe(["Event", "Override"]),
            m => m.CalculatedAmount.ShouldBe(2400m));

        void ItShouldReportNothingInOtherMonths() => layers.Where(m => m.Month != 9)
            .ShouldAllBe(m => m.Layers.Count == 0 && m.CalculatedAmount == null);
    }

    [Test]
    public async Task SettingAMonthAgainReplacesItsAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto service, _) = await SetUpHomeAsync(factory, client, year);
        (await SetAsync(client, year, service.Id, 9, 2400m)).EnsureSuccessStatusCode();

        (await SetAsync(client, year, service.Id, 9, 3100m)).EnsureSuccessStatusCode();
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, service.Id);

        ItShouldPlanTheNewAmount();
        ItShouldStoreOneAmount();

        void ItShouldPlanTheNewAmount() => Months(plan, home, service)[8].ShouldBe(3100m);

        void ItShouldStoreOneAmount() => stored.EventAmounts.ShouldHaveSingleItem().Amount.Amount.ShouldBe(3100m);
    }

    [Test]
    public async Task AnAmountBeforeTheCurrentMonthIsRefusedWith422AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto service, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage response = await SetAsync(client, year, service.Id, 4, 100m);
        string? code = await CodeOfAsync(response);
        Line stored = await StoredLineAsync(factory, year, service.Id);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => code.ShouldBe("Budget.EventAmountMonthFrozen");

        void ItShouldChangeNothing() => stored.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldBeEmpty(),
            l => l.PlannedAmounts.ShouldBeEmpty());
    }

    [Test]
    public async Task AnAmountOnALineThatIsNotAnEventLineIsRefusedWith422AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, _, LineDto water) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage response = await SetAsync(client, year, water.Id, 9, 100m);
        string? code = await CodeOfAsync(response);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => code.ShouldBe("Budget.NotAnEventLine");

        void ItShouldChangeNothing() => stored.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldBeEmpty(),
            l => l.PlannedAmounts.ShouldBeEmpty());
    }

    [Test]
    public async Task AnAmountIsRefusedForAMissingBudgetOrLineAMonthOutsideTheYearOrANegativeAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto service, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage noBudget = await SetAsync(client, TestYears.Next(), service.Id, 6, 1m);
        HttpResponseMessage unknownLine = await SetAsync(client, year, Guid.NewGuid(), 6, 1m);
        HttpResponseMessage zero = await SetAsync(client, year, service.Id, 0, 1m);
        HttpResponseMessage thirteen = await SetAsync(client, year, service.Id, 13, 1m);
        HttpResponseMessage negative = await SetAsync(client, year, service.Id, 6, -1m);
        HttpResponseMessage[] responses = [noBudget, unknownLine, zero, thirteen, negative];
        string?[] codes = await Task.WhenAll(responses.Select(CodeOfAsync));
        Line stored = await StoredLineAsync(factory, year, service.Id);

        ItShouldRefuseEachOfThem();
        ItShouldSayWhyForEach();
        ItShouldChangeNothing();

        void ItShouldRefuseEachOfThem() => responses.Select(r => r.StatusCode).ShouldBe([
            HttpStatusCode.NotFound, HttpStatusCode.NotFound,
            HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest
        ]);

        void ItShouldSayWhyForEach() => codes.ShouldBe([
            "Budget.NotFound", "Budget.LineNotFound",
            "Budget.InvalidMonth", "Budget.InvalidMonth", "Budget.InvalidEventAmount"
        ]);

        void ItShouldChangeNothing() => stored.EventAmounts.ShouldBeEmpty();
    }

    [Test]
    public async Task AZeroAmountIsAccepted()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto service, _) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage response = await SetAsync(client, year, service.Id, 6, 0m);

        ItShouldBeAccepted();

        void ItShouldBeAccepted() => response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffSettingAnAmountAnswers404()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await SetAsync(client, 2027, Guid.NewGuid(), 6, 1m);

        ItShouldNotFindIt();

        void ItShouldNotFindIt() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task AMemberRemovesAnAmountAndTheMonthPlansR0Again()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto service, _) = await SetUpHomeAsync(factory, client, year);
        (await SetAsync(client, year, service.Id, 9, 2400m)).EnsureSuccessStatusCode();
        (await SetAsync(client, year, service.Id, 11, 300m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await RemoveAsync(client, year, service.Id, 9);
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, service.Id);

        ItShouldAnswer204();
        ItShouldPlanR0InSeptemberAndKeepNovember();
        ItShouldDeleteTheStoredAmountAndKeepNovembers();

        void ItShouldAnswer204() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldPlanR0InSeptemberAndKeepNovember() => Months(plan, home, service)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 300m, 0m]);

        void ItShouldDeleteTheStoredAmountAndKeepNovembers() => stored.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldHaveSingleItem().Month.ShouldBe(11),
            l => l.PlannedAmounts.Single(p => p.Month == 9).Amount.Amount.ShouldBe(0m));
    }

    [Test]
    public async Task RemovingAnAmountOnAFrozenMonthIsRefusedWith422AndKeepsIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory march = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 3, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient marchClient = await march.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto service, _) = await SetUpHomeAsync(march, marchClient, year);
        (await SetAsync(marchClient, year, service.Id, 3, 250m)).EnsureSuccessStatusCode();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient mayClient = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await RemoveAsync(mayClient, year, service.Id, 3);
        string? code = await CodeOfAsync(response);
        Line stored = await StoredLineAsync(may, year, service.Id);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldKeepTheAmountAndWhatMarchPlans();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => code.ShouldBe("Budget.EventAmountMonthFrozen");

        void ItShouldKeepTheAmountAndWhatMarchPlans() => stored.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldHaveSingleItem().Amount.Amount.ShouldBe(250m),
            l => l.PlannedAmounts.Single(p => p.Month == 3).Amount.Amount.ShouldBe(250m));
    }

    [Test]
    public async Task RemovingAnAmountTwiceAnswers404TheSecondTime()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto service, _) = await SetUpHomeAsync(factory, client, year);
        (await SetAsync(client, year, service.Id, 6, 300m)).EnsureSuccessStatusCode();

        HttpResponseMessage first = await RemoveAsync(client, year, service.Id, 6);
        HttpResponseMessage second = await RemoveAsync(client, year, service.Id, 6);
        string? code = await CodeOfAsync(second);

        ItShouldRemoveItTheFirstTime();
        ItShouldSayThereIsNoAmountTheSecondTime();

        void ItShouldRemoveItTheFirstTime() => first.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldSayThereIsNoAmountTheSecondTime() => second.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => code.ShouldBe("Budget.EventAmountNotFound"));
    }

    [Test]
    public async Task RemovingAnAmountIsRefusedForAMissingBudgetOrLineAnotherLineTypeOrAMonthOutsideTheYear()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto service, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await SetAsync(client, year, service.Id, 6, 300m)).EnsureSuccessStatusCode();

        HttpResponseMessage noBudget = await RemoveAsync(client, TestYears.Next(), service.Id, 6);
        HttpResponseMessage unknownLine = await RemoveAsync(client, year, Guid.NewGuid(), 6);
        HttpResponseMessage notAnEventLine = await RemoveAsync(client, year, water.Id, 6);
        HttpResponseMessage monthWithoutAnAmount = await RemoveAsync(client, year, service.Id, 7);
        HttpResponseMessage zero = await RemoveAsync(client, year, service.Id, 0);
        HttpResponseMessage thirteen = await RemoveAsync(client, year, service.Id, 13);
        HttpResponseMessage[] responses = [noBudget, unknownLine, notAnEventLine, monthWithoutAnAmount, zero, thirteen];
        string?[] codes = await Task.WhenAll(responses.Select(CodeOfAsync));
        Line stored = await StoredLineAsync(factory, year, service.Id);

        ItShouldRefuseEachOfThem();
        ItShouldSayWhyForEach();
        ItShouldKeepTheAmount();

        void ItShouldRefuseEachOfThem() => responses.Select(r => r.StatusCode).ShouldBe([
            HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.UnprocessableEntity,
            HttpStatusCode.NotFound, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest
        ]);

        void ItShouldSayWhyForEach() => codes.ShouldBe([
            "Budget.NotFound", "Budget.LineNotFound", "Budget.NotAnEventLine",
            "Budget.EventAmountNotFound", "Budget.InvalidMonth", "Budget.InvalidMonth"
        ]);

        void ItShouldKeepTheAmount() => stored.EventAmounts.ShouldHaveSingleItem().Month.ShouldBe(6);
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffRemovingAnAmountAnswers404()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await RemoveAsync(client, 2027, Guid.NewGuid(), 6);

        ItShouldNotFindIt();

        void ItShouldNotFindIt() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static decimal[] Months(PlanDto plan, CategoryDto category, LineDto line) =>
        [.. plan.Categories.Single(c => c.Id == category.Id).Lines.Single(l => l.Id == line.Id).Months];

    private async Task<(CategoryDto Home, LineDto Service, LineDto Water)> SetUpHomeAsync(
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

        return (
            home,
            await AddLineAsync(client, year, home, member, "Car service", LineType.Event),
            await AddLineAsync(client, year, home, member, "Water", LineType.Fixed));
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

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, int year, Guid lineId, int month, decimal amount) =>
        client.PutAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/event-amounts/{month}", new EventAmountRequest(amount), Cancellation);

    private static Task<HttpResponseMessage> RemoveAsync(HttpClient client, int year, Guid lineId, int month) =>
        client.DeleteAsync($"/api/budgets/{year}/lines/{lineId}/event-amounts/{month}", Cancellation);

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
