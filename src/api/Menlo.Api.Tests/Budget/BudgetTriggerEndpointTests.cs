using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The trigger endpoints under <c>/api/budgets/{year}/triggers</c>, against a real PostgreSQL database, with the
/// current month pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetTriggerEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberAddsATriggerAndItIsStoredAsExpected()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);

        HttpResponseMessage response = await AddAsync(client, year, new AddTriggerRequest("New school", 8));
        TriggerDto? added = await response.Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation);
        IReadOnlyList<Trigger> stored = await StoredAsync(factory, year);

        ItShouldAnswerCreatedWithTheTrigger();
        ItShouldPointToTheTrigger();
        ItShouldStoreItAsExpected();

        void ItShouldAnswerCreatedWithTheTrigger() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            _ => added.ShouldNotBeNull().ShouldSatisfyAllConditions(
                a => a.Name.ShouldBe("New school"),
                a => a.ExpectedMonth.ShouldBe(8),
                a => a.State.ShouldBe(TriggerState.Expected)));

        void ItShouldPointToTheTrigger() => response.Headers.Location.ShouldBe(
            new Uri($"/api/budgets/{year}/triggers/{added!.Id}", UriKind.Relative));

        void ItShouldStoreItAsExpected() => stored.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            t => t.Id.Value.ShouldBe(added!.Id),
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.ExpectedMonth.ShouldBe(8));
    }

    [Test]
    public async Task ATriggerIsMovedRenamedAndRealizedAndTheListShowsIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        TriggerDto bonus = await AddedAsync(client, year, new AddTriggerRequest("Bonus", 11));
        TriggerDto school = await AddedAsync(client, year, new AddTriggerRequest("New school", 8));

        HttpResponseMessage moved = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/triggers/{school.Id}", new UpdateTriggerRequest("Big school", 6), Cancellation);
        HttpResponseMessage realized = await client.PostAsync($"/api/budgets/{year}/triggers/{school.Id}/realize", null, Cancellation);
        TriggerDto? realizedDto = await realized.Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation);
        IReadOnlyList<TriggerDto>? listed = await client.GetFromJsonAsync<IReadOnlyList<TriggerDto>>(
            $"/api/budgets/{year}/triggers", Json, Cancellation);
        IReadOnlyList<Trigger> stored = await StoredAsync(factory, year);

        ItShouldMoveAndRenameIt();
        ItShouldRealizeItWithoutMovingIt();
        ItShouldListThemEarliestFirst();
        ItShouldStoreTheChanges();

        void ItShouldMoveAndRenameIt() => moved.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldRealizeItWithoutMovingIt() => realizedDto.ShouldNotBeNull().ShouldSatisfyAllConditions(
            t => realized.StatusCode.ShouldBe(HttpStatusCode.OK),
            t => t.State.ShouldBe(TriggerState.Realized),
            t => t.ExpectedMonth.ShouldBe(6));

        void ItShouldListThemEarliestFirst() => listed.ShouldNotBeNull().Select(t => (t.Name, t.ExpectedMonth, t.State))
            .ShouldBe([("Big school", 6, TriggerState.Realized), ("Bonus", 11, TriggerState.Expected)]);

        void ItShouldStoreTheChanges() => stored.Single(t => t.Id.Value == school.Id).ShouldSatisfyAllConditions(
            t => t.Name.ShouldBe("Big school"),
            t => t.ExpectedMonth.ShouldBe(6),
            t => t.State.ShouldBe(TriggerState.Realized));
    }

    [Test]
    public async Task ATriggerBeforeTheCurrentMonthIsRefusedWith422AndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        TriggerDto school = await AddedAsync(client, year, new AddTriggerRequest("New school", 8));

        HttpResponseMessage add = await AddAsync(client, year, new AddTriggerRequest("Bonus", 4));
        HttpResponseMessage move = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/triggers/{school.Id}", new UpdateTriggerRequest(null, 4), Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await move.Content.ReadAsStringAsync(Cancellation));
        IReadOnlyList<Trigger> stored = await StoredAsync(factory, year);

        ItShouldBeUnprocessable();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldBeUnprocessable() => new[] { add, move }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.UnprocessableEntity);

        void ItShouldSayWhy() => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.TriggerMonthFrozen");

        void ItShouldChangeNothing() => stored.ShouldHaveSingleItem().ExpectedMonth.ShouldBe(8);
    }

    [Test]
    public async Task AnInvalidTriggerIsRefusedWith400()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);

        HttpResponseMessage noName = await AddAsync(client, year, new AddTriggerRequest(" ", 8));
        HttpResponseMessage longName = await AddAsync(client, year, new AddTriggerRequest(new string('a', 91), 8));
        HttpResponseMessage badMonth = await AddAsync(client, year, new AddTriggerRequest("Bonus", 13));
        IReadOnlyList<Trigger> stored = await StoredAsync(factory, year);

        new[] { noName, longName, badMonth }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);
        stored.ShouldBeEmpty();
    }

    [Test]
    public async Task ARemovedTriggerIsGone()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        TriggerDto school = await AddedAsync(client, year, new AddTriggerRequest("New school", 8));

        HttpResponseMessage removed = await client.DeleteAsync($"/api/budgets/{year}/triggers/{school.Id}", Cancellation);
        HttpResponseMessage again = await client.DeleteAsync($"/api/budgets/{year}/triggers/{school.Id}", Cancellation);
        IReadOnlyList<Trigger> stored = await StoredAsync(factory, year);

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        again.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        stored.ShouldBeEmpty();
    }

    [Test]
    public async Task ThereIsNoJsonRouteToPutATriggerBack()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        TriggerDto trigger = (await (await AddAsync(client, year, new AddTriggerRequest("Bonus", 8))).Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation))!;
        (await client.PostAsync($"/api/budgets/{year}/triggers/{trigger.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();

        string[] routes =
        [
            .. factory.Services.GetServices<EndpointDataSource>()
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Select(e => e.RoutePattern.RawText ?? string.Empty)
                .Where(text => text.StartsWith("api/", StringComparison.OrdinalIgnoreCase) || text.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        ];
        HttpResponseMessage[] guesses =
        [
            await client.PostAsync($"/api/budgets/{year}/triggers/{trigger.Id}/not-happened", null, Cancellation),
            await client.PostAsync($"/api/budgets/{year}/triggers/{trigger.Id}/unrealize", null, Cancellation),
            await client.PatchAsJsonAsync($"/api/budgets/{year}/triggers/{trigger.Id}", new { state = "Expected" }, Cancellation)
        ];
        IReadOnlyList<TriggerDto> stored = (await client.GetFromJsonAsync<IReadOnlyList<TriggerDto>>($"/api/budgets/{year}/triggers", Json, Cancellation))!;

        routes.ShouldNotBeEmpty();
        routes.ShouldAllBe(r => !r.Contains("not-happened", StringComparison.OrdinalIgnoreCase) && !r.Contains("unrealize", StringComparison.OrdinalIgnoreCase));
        guesses.Take(2).ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound || r.StatusCode == HttpStatusCode.MethodNotAllowed);
        stored.Single().State.ShouldBe(TriggerState.Realized);
    }

    [Test]
    public async Task AMissingBudgetOrTriggerAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid missing = Guid.NewGuid();

        HttpResponseMessage[] noBudget =
        [
            await client.GetAsync($"/api/budgets/{year}/triggers", Cancellation),
            await AddAsync(client, year, new AddTriggerRequest("Bonus", 8)),
            await client.PatchAsJsonAsync($"/api/budgets/{year}/triggers/{missing}", new UpdateTriggerRequest("Name", null), Cancellation),
            await client.PostAsync($"/api/budgets/{year}/triggers/{missing}/realize", null, Cancellation),
            await client.DeleteAsync($"/api/budgets/{year}/triggers/{missing}", Cancellation)
        ];
        await CreateBudgetAsync(client, year);
        HttpResponseMessage[] noTrigger =
        [
            await client.PatchAsJsonAsync($"/api/budgets/{year}/triggers/{missing}", new UpdateTriggerRequest("Name", null), Cancellation),
            await client.PostAsync($"/api/budgets/{year}/triggers/{missing}/realize", null, Cancellation),
            await client.DeleteAsync($"/api/budgets/{year}/triggers/{missing}", Cancellation)
        ];

        noBudget.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
        noTrigger.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheTriggerEndpointsAnswer404WhileTheBudgetFeatureIsOff()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" },
            MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage list = await client.GetAsync($"/api/budgets/{year}/triggers", Cancellation);
        HttpResponseMessage add = await AddAsync(client, year, new AddTriggerRequest("Bonus", 8));

        new[] { list, add }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    private static async Task CreateBudgetAsync(HttpClient client, int year) =>
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int year, AddTriggerRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/triggers", request, Cancellation);

    private static async Task<TriggerDto> AddedAsync(HttpClient client, int year, AddTriggerRequest request)
    {
        HttpResponseMessage response = await AddAsync(client, year, request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<IReadOnlyList<Trigger>> StoredAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
        return [.. budget.Triggers];
    }
}
