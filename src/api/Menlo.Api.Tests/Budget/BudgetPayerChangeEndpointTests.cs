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
/// <c>POST /api/budgets/{year}/lines/{id}/payers</c> against a real PostgreSQL database, with the current month
/// pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPayerChangeEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberChangesWhoPaysFromAMonthAndItIsStoredAndShownOnTheLine()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (LineDto water, Guid first) = await SetUpLineAsync(factory, client, year);
        Guid second = (await ProvisionAsync(factory)).Id.Value;
        List<PayerDto> split = [new(first, 60), new(second, 40)];

        HttpResponseMessage response = await ChangeAsync(client, year, water.Id, new PayersChangeRequest(7, split));
        PayersChangeDto? changed = await response.Content.ReadFromJsonAsync<PayersChangeDto>(Json, Cancellation);
        Line stored = await StoredLineAsync(factory, year, water.Id);
        HttpResponseMessage read = await client.PatchAsJsonAsync($"/api/budgets/{year}/lines/{water.Id}", new EditLineRequest(), Cancellation);
        LineDto? line = await read.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);

        response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            r => r.Headers.Location.ShouldBe(new Uri($"/api/budgets/{year}/lines/{water.Id}/payers", UriKind.Relative)));
        changed.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.FromMonth.ShouldBe(7),
            c => c.Payers.ShouldBe(split, ignoreOrder: true));
        stored.PayersFor(6, new Dictionary<TriggerId, int>()).ShouldHaveSingleItem().UserId.Value.ShouldBe(first);
        stored.PayersFor(7, new Dictionary<TriggerId, int>()).Select(p => (p.UserId.Value, p.Percent)).ShouldBe([(first, 60), (second, 40)], ignoreOrder: true);
        line.ShouldNotBeNull().PayerChanges.ShouldNotBeNull().ShouldHaveSingleItem().FromMonth.ShouldBe(7);
    }

    [Test]
    public async Task ALaterChangeInTheSameMonthReplacesTheFirst()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (LineDto water, Guid first) = await SetUpLineAsync(factory, client, year);
        Guid second = (await ProvisionAsync(factory)).Id.Value;
        (await ChangeAsync(client, year, water.Id, new PayersChangeRequest(7, [new(first, 50), new(second, 50)]))).EnsureSuccessStatusCode();
        (await ChangeAsync(client, year, water.Id, new PayersChangeRequest(7, [new(second, 100)]))).EnsureSuccessStatusCode();

        Line stored = await StoredLineAsync(factory, year, water.Id);

        stored.PayerChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.UserId.Value.ShouldBe(second),
            c => c.Percent.ShouldBe(100));
    }

    [Test]
    public async Task AFrozenMonthOrAPayerWhoHasNotSignedInIsRefusedWith422()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (LineDto water, Guid first) = await SetUpLineAsync(factory, client, year);

        HttpResponseMessage frozen = await ChangeAsync(client, year, water.Id, new PayersChangeRequest(4, [new(first, 100)]));
        HttpResponseMessage stranger = await ChangeAsync(client, year, water.Id, new PayersChangeRequest(7, [new(Guid.NewGuid(), 100)]));

        (frozen.StatusCode, stranger.StatusCode).ShouldBe((HttpStatusCode.UnprocessableEntity, HttpStatusCode.UnprocessableEntity));
        (await StoredLineAsync(factory, year, water.Id)).PayerChanges.ShouldBeEmpty();
    }

    [Test]
    public async Task SharesThatDoNotAddUpTo100AreRefusedWith400()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (LineDto water, Guid first) = await SetUpLineAsync(factory, client, year);

        HttpResponseMessage response = await ChangeAsync(client, year, water.Id, new PayersChangeRequest(7, [new(first, 90)]));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AnUnknownLineOrYearIsRefusedWith404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, Guid first) = await SetUpLineAsync(factory, client, year);
        PayersChangeRequest request = new(7, [new(first, 100)]);

        HttpResponseMessage noLine = await ChangeAsync(client, year, Guid.NewGuid(), request);
        HttpResponseMessage noYear = await ChangeAsync(client, year + 1000, Guid.NewGuid(), request);

        (noLine.StatusCode, noYear.StatusCode).ShouldBe((HttpStatusCode.NotFound, HttpStatusCode.NotFound));
    }

    [Test]
    public async Task WithTheBudgetOffTheEndpointAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" }, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await ChangeAsync(client, year, Guid.NewGuid(), new PayersChangeRequest(7, [new(Guid.NewGuid(), 100)]));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, int year, Guid lineId, PayersChangeRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/payers", request, Cancellation);

    private static Task<User> ProvisionAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Payer Change Member");

    private static async Task<(LineDto Line, Guid Payer)> SetUpLineAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await ProvisionAsync(factory);

        HttpResponseMessage lineResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        lineResponse.EnsureSuccessStatusCode();
        return ((await lineResponse.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull(), member.Id.Value);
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
