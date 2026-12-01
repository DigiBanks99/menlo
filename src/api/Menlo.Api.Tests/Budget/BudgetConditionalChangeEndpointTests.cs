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
/// <c>POST</c> and <c>DELETE /api/budgets/{year}/lines/{id}/conditional-changes</c>, and how they follow their trigger,
/// against a real PostgreSQL database, with the current month pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetConditionalChangeEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberTiesAChangeToATriggerAndTheLineRisesFromItsMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);

        HttpResponseMessage response = await AddAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, 10m, null));
        ConditionalChangeDto? added = await response.Content.ReadFromJsonAsync<ConditionalChangeDto>(Json, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldAnswerCreatedWithTheChange();
        ItShouldPointToTheChange();
        ItShouldReportTheRecalculatedMonths();
        ItShouldShowItInThePlan();
        ItShouldStoreTheRateAndTheTrigger();

        void ItShouldAnswerCreatedWithTheChange() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            _ => added.ShouldNotBeNull().ShouldSatisfyAllConditions(
                a => a.LineId.ShouldBe(water.Id),
                a => a.TriggerId.ShouldBe(school.Id),
                a => a.Percent.ShouldBe(10m),
                a => a.Amount.ShouldBeNull()));

        void ItShouldPointToTheChange() => response.Headers.Location.ShouldBe(
            new Uri($"/api/budgets/{year}/lines/{water.Id}/conditional-changes/{added!.Id}", UriKind.Relative));

        void ItShouldReportTheRecalculatedMonths() => added!.Months.Select(m => (m.Month, m.Amount))
            .ShouldBe([(5, 1000m), (6, 1000m), (7, 1000m), (8, 1100m), (9, 1100m), (10, 1100m), (11, 1100m), (12, 1100m)]);

        void ItShouldShowItInThePlan() => plan.Categories.Single(c => c.Id == home.Id).Lines.Single().ShouldSatisfyAllConditions(
            l => l.Months.ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m]),
            l => l.ConditionalChanges.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(added!.Id));

        void ItShouldStoreTheRateAndTheTrigger() => stored.ConditionalChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.TriggerId.Value.ShouldBe(school.Id),
            c => c.Percent.ShouldBe(10m),
            c => c.Amount.ShouldBeNull());
    }

    [Test]
    public async Task MovingTheTriggerMovesTheChangeAndTheStoredPlan()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);
        (await AddAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, null, 250m))).EnsureSuccessStatusCode();

        HttpResponseMessage moved = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/triggers/{school.Id}", new UpdateTriggerRequest(null, 6), Cancellation);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        moved.StatusCode.ShouldBe(HttpStatusCode.OK);
        stored.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)
            .ShouldBe([1000m, 1250m, 1250m, 1250m, 1250m, 1250m, 1250m, 1250m]);
    }

    [Test]
    public async Task ATriggerWithChangesCantBeDeletedUntilTheyAre()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);
        HttpResponseMessage added = await AddAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, 10m, null));
        ConditionalChangeDto change = (await added.Content.ReadFromJsonAsync<ConditionalChangeDto>(Json, Cancellation)).ShouldNotBeNull();

        HttpResponseMessage refused = await client.DeleteAsync($"/api/budgets/{year}/triggers/{school.Id}", Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Cancellation));
        HttpResponseMessage removedChange = await client.DeleteAsync(
            $"/api/budgets/{year}/lines/{water.Id}/conditional-changes/{change.Id}", Cancellation);
        HttpResponseMessage removedTrigger = await client.DeleteAsync($"/api/budgets/{year}/triggers/{school.Id}", Cancellation);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldRefuseWith409();
        ItShouldSayWhy();
        ItShouldAllowItOnceTheChangeIsGone();

        void ItShouldRefuseWith409() => refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        void ItShouldSayWhy() => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.TriggerHasConditionalChanges");

        void ItShouldAllowItOnceTheChangeIsGone() => new[] { removedChange, removedTrigger }.ShouldSatisfyAllConditions(
            r => r.ShouldAllBe(x => x.StatusCode == HttpStatusCode.NoContent),
            _ => stored.ConditionalChanges.ShouldBeEmpty());
    }

    [Test]
    public async Task RemovingAChangeRecalculatesTheLineFromTheCurrentMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);
        HttpResponseMessage added = await AddAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, 10m, null));
        ConditionalChangeDto change = (await added.Content.ReadFromJsonAsync<ConditionalChangeDto>(Json, Cancellation)).ShouldNotBeNull();

        HttpResponseMessage removed = await client.DeleteAsync(
            $"/api/budgets/{year}/lines/{water.Id}/conditional-changes/{change.Id}", Cancellation);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        stored.PlannedAmounts.Where(p => p.Month >= 5).ShouldAllBe(p => p.Amount.Amount == 1000m);
    }

    [Test]
    public async Task AnInvalidChangeIsRefusedWith400()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);

        HttpResponseMessage neither = await AddAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, null, null));
        HttpResponseMessage both = await AddAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, 10m, 100m));
        HttpResponseMessage belowMinusHundred = await AddAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, -101m, null));
        Line stored = await StoredLineAsync(factory, year, water.Id);

        new[] { neither, both, belowMinusHundred }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);
        stored.ConditionalChanges.ShouldBeEmpty();
    }

    [Test]
    public async Task AMissingBudgetLineTriggerOrChangeAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid missing = Guid.NewGuid();

        HttpResponseMessage noBudget = await AddAsync(client, year, missing, new ConditionalChangeRequest(missing, 10m, null));
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);

        HttpResponseMessage[] responses =
        [
            noBudget,
            await AddAsync(client, year, missing, new ConditionalChangeRequest(school.Id, 10m, null)),
            await AddAsync(client, year, water.Id, new ConditionalChangeRequest(missing, 10m, null)),
            await client.DeleteAsync($"/api/budgets/{year}/lines/{missing}/conditional-changes/{missing}", Cancellation),
            await client.DeleteAsync($"/api/budgets/{year}/lines/{water.Id}/conditional-changes/{missing}", Cancellation)
        ];

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int year, Guid lineId, ConditionalChangeRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/conditional-changes", request, Cancellation);

    private static async Task<TriggerDto> AddTriggerAsync(HttpClient client, int year, string name, int month)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/triggers", new AddTriggerRequest(name, month), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation)).ShouldNotBeNull();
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
            displayName: "Conditional Change Member");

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
