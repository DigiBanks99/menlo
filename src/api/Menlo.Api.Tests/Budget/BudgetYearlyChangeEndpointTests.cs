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
/// <c>POST</c> and <c>DELETE /api/budgets/{year}/lines/{id}/yearly-changes</c>, and year copy planning them again,
/// against a real PostgreSQL database, with the current month pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetYearlyChangeEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberAddsAYearlyChangeAndTheLineIsPlannedAtItFromThatMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await AddAsync(client, year, water.Id, new YearlyChangeRequest(6, 10m, null));
        YearlyChangeDto? added = await response.Content.ReadFromJsonAsync<YearlyChangeDto>(Json, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldAnswerCreatedWithTheChange();
        ItShouldPointToTheChange();
        ItShouldReportTheRecalculatedMonths();
        ItShouldShowItInThePlan();
        ItShouldStoreTheRate();

        void ItShouldAnswerCreatedWithTheChange() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            _ => added.ShouldNotBeNull().ShouldSatisfyAllConditions(
                a => a.LineId.ShouldBe(water.Id),
                a => a.FromMonth.ShouldBe(6),
                a => a.Percent.ShouldBe(10m),
                a => a.Amount.ShouldBeNull()));

        void ItShouldPointToTheChange() => response.Headers.Location.ShouldBe(
            new Uri($"/api/budgets/{year}/lines/{water.Id}/yearly-changes/{added!.Id}", UriKind.Relative));

        void ItShouldReportTheRecalculatedMonths() => added!.Months.Select(m => (m.Month, m.Amount))
            .ShouldBe([(5, 1000m), (6, 1100m), (7, 1100m), (8, 1100m), (9, 1100m), (10, 1100m), (11, 1100m), (12, 1100m)]);

        void ItShouldShowItInThePlan() => plan.Categories.Single(c => c.Id == home.Id).Lines.Single().ShouldSatisfyAllConditions(
            l => l.Months.ShouldBe([0m, 0m, 0m, 0m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m]),
            l => l.YearlyChanges.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(added!.Id));

        void ItShouldStoreTheRate() => stored.YearlyChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            y => y.FromMonth.ShouldBe(6),
            y => y.Percent.ShouldBe(10m),
            y => y.Amount.ShouldBeNull());
    }

    [Test]
    public async Task AnAmountIsStoredAsAnAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await AddAsync(client, year, water.Id, new YearlyChangeRequest(8, null, 150m));
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        plan.Categories.Single().Lines.Single().Months
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1150m, 1150m, 1150m, 1150m, 1150m]);
        stored.YearlyChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            y => y.Percent.ShouldBeNull(),
            y => y.Amount!.Value.Amount.ShouldBe(150m));
    }

    [Test]
    public async Task RemovingAYearlyChangeRecalculatesFromTheCurrentMonthOnly()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();
        YearlyChangeDto added = await AddedAsync(client, year, water.Id, new YearlyChangeRequest(5, 10m, null));

        HttpResponseMessage response = await client.DeleteAsync(
            $"/api/budgets/{year}/lines/{water.Id}/yearly-changes/{added.Id}", Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldAnswerNoContent();
        ItShouldLeaveOutTheRise();
        ItShouldForgetTheChange();

        void ItShouldAnswerNoContent() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldLeaveOutTheRise() => plan.Categories.Single().Lines.Single().Months
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldForgetTheChange() => stored.YearlyChanges.ShouldBeEmpty();
    }

    [Test]
    public async Task AYearlyChangeFromAFrozenMonthIsRefusedWith422AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await AddAsync(client, year, water.Id, new YearlyChangeRequest(4, 10m, null));
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldBeUnprocessable() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.YearlyChangeMonthFrozen");

        void ItShouldChangeNothing() => stored.ShouldSatisfyAllConditions(
            l => l.YearlyChanges.ShouldBeEmpty(),
            l => l.PlannedAmounts.Where(p => p.Month >= 5).ShouldAllBe(p => p.Amount.Amount == 1000m));
    }

    [Test]
    public async Task AnInvalidYearlyChangeIsRefusedWith400()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage neither = await AddAsync(client, year, water.Id, new YearlyChangeRequest(6, null, null));
        HttpResponseMessage both = await AddAsync(client, year, water.Id, new YearlyChangeRequest(6, 10m, 100m));
        HttpResponseMessage badMonth = await AddAsync(client, year, water.Id, new YearlyChangeRequest(13, 10m, null));
        HttpResponseMessage belowMinusHundred = await AddAsync(client, year, water.Id, new YearlyChangeRequest(6, -101m, null));
        Line stored = await StoredLineAsync(factory, year, water.Id);

        new[] { neither, both, badMonth, belowMinusHundred }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);
        stored.YearlyChanges.ShouldBeEmpty();
    }

    [Test]
    public async Task AMissingBudgetLineOrYearlyChangeAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        YearlyChangeRequest request = new(6, 10m, null);

        HttpResponseMessage noBudget = await AddAsync(client, TestYears.Next(), water.Id, request);
        HttpResponseMessage unknownLine = await AddAsync(client, year, Guid.NewGuid(), request);
        HttpResponseMessage removeNoBudget = await client.DeleteAsync(
            $"/api/budgets/{TestYears.Next()}/lines/{water.Id}/yearly-changes/{Guid.NewGuid()}", Cancellation);
        HttpResponseMessage removeUnknownLine = await client.DeleteAsync(
            $"/api/budgets/{year}/lines/{Guid.NewGuid()}/yearly-changes/{Guid.NewGuid()}", Cancellation);
        HttpResponseMessage removeUnknownChange = await client.DeleteAsync(
            $"/api/budgets/{year}/lines/{water.Id}/yearly-changes/{Guid.NewGuid()}", Cancellation);

        new[] { noBudget, unknownLine, removeNoBudget, removeUnknownLine, removeUnknownChange }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task YearCopyPlansTheYearlyChangeAgainAtLastYearsRate()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 1, water.Id, 1000m)).EnsureSuccessStatusCode();
        await AddedAsync(client, year, water.Id, new YearlyChangeRequest(6, 10m, null));

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        PlanDto thisYear = await GetPlanAsync(client, year);
        PlanDto nextYear = await GetPlanAsync(client, year + 1);
        Line stored = await StoredLineAsync(factory, year + 1, nextYear.Categories.Single().Lines.Single().Id);

        ItShouldCopyTheBudget();
        ItShouldStartNextYearAtThisYearsDecemberAmount();
        ItShouldRaiseNextYearFromJuneAtTheSameRate();
        ItShouldStoreItsOwnYearlyChange();
        ItShouldLeaveThisYearAsItWas();

        void ItShouldCopyTheBudget() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldStartNextYearAtThisYearsDecemberAmount() => nextYear.Categories.Single().Lines.Single().Months
            .Take(5).ShouldAllBe(amount => amount == 1100m);

        void ItShouldRaiseNextYearFromJuneAtTheSameRate() => nextYear.Categories.Single().Lines.Single().Months
            .Skip(5).ShouldAllBe(amount => amount == 1210m);

        void ItShouldStoreItsOwnYearlyChange() => stored.YearlyChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            y => y.FromMonth.ShouldBe(6),
            y => y.Percent.ShouldBe(10m),
            y => y.Id.Value.ShouldNotBe(thisYear.Categories.Single().Lines.Single().YearlyChanges!.Single().Id));

        void ItShouldLeaveThisYearAsItWas() => thisYear.Categories.Single().Lines.Single().Months
            .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m]);
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int year, Guid lineId, YearlyChangeRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/yearly-changes", request, Cancellation);

    private static async Task<YearlyChangeDto> AddedAsync(HttpClient client, int year, Guid lineId, YearlyChangeRequest request)
    {
        HttpResponseMessage response = await AddAsync(client, year, lineId, request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<YearlyChangeDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<(CategoryDto Home, LineDto Water)> SetUpHomeAsync(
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
            displayName: "Yearly Change Member");

        HttpResponseMessage lineResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                home.Id,
                "Water",
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        lineResponse.EnsureSuccessStatusCode();
        LineDto water = (await lineResponse.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();

        return (home, water);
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
