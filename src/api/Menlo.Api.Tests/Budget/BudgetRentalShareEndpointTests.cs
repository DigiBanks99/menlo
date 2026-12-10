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
/// <c>POST /api/budgets/{year}/lines/{id}/rental-shares</c> against a real PostgreSQL database, with the current month
/// pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetRentalShareEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberSetsARentalShareFromAMonthAndItIsStored()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 30m, 6));
        RentalShareDto? share = await response.Content.ReadFromJsonAsync<RentalShareDto>(Json, Cancellation);
        Line stored = await StoredLineAsync(factory, year, water.Id);

        ItShouldAnswerCreatedWithTheShare();
        ItShouldStoreTheShare();

        void ItShouldAnswerCreatedWithTheShare() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            r => r.Headers.Location.ShouldBe(new Uri($"/api/budgets/{year}/lines/{water.Id}/rental-shares", UriKind.Relative)),
            _ => share.ShouldBe(new RentalShareDto(water.Id, unit.Id, 6, 30m)));

        void ItShouldStoreTheShare() => stored.RentalShares.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            s => s.RentalUnitId.ShouldBe(new RentalUnitId(unit.Id)),
            s => s.FromMonth.ShouldBe(6),
            s => s.Percent.ShouldBe(30m));
    }

    [Test]
    public async Task ALaterShareReplacesTheEarlierOneFromItsMonthAndTheLineShowsBoth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto unit = await AddUnitAsync(client);
        (await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 30m, 6))).EnsureSuccessStatusCode();
        (await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 40m, 9))).EnsureSuccessStatusCode();
        (await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 35m, 9))).EnsureSuccessStatusCode();

        // A change that names nothing leaves the line as it is, and answers with it
        HttpResponseMessage read = await client.PatchAsJsonAsync($"/api/budgets/{year}/lines/{water.Id}", new EditLineRequest(), Cancellation);
        LineDto? line = await read.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);

        line.ShouldNotBeNull().RentalShares.ShouldBe(
            [new LineRentalShareDto(unit.Id, 6, 30m), new LineRentalShareDto(unit.Id, 9, 35m)]);
    }

    [Test]
    public async Task AShareOfZeroEndsTheShare()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto unit = await AddUnitAsync(client);
        (await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 30m, 6))).EnsureSuccessStatusCode();

        HttpResponseMessage response = await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 0m, 10));
        Line stored = await StoredLineAsync(factory, year, water.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        stored.RentalShareFor(new RentalUnitId(unit.Id), 9, new Dictionary<TriggerId, int>()).ShouldBe(30m);
        stored.RentalShareFor(new RentalUnitId(unit.Id), 10, new Dictionary<TriggerId, int>()).ShouldBe(0m);
    }

    [Test]
    [Arguments(-1)]
    [Arguments(101)]
    public async Task APercentageOutsideZeroToOneHundredIsRefused(int percent)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, percent, 6));

        await ItShouldBeRefused(response, HttpStatusCode.BadRequest, "Budget.InvalidRentalShare");
        await ItShouldStoreNothing(factory, year, water.Id);
    }

    [Test]
    public async Task SharesThatWouldAddUpToMoreThanAllOfTheLineAreRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto flat = await AddUnitAsync(client);
        RentalUnitDto cottage = await AddUnitAsync(client);
        (await SetAsync(client, year, water.Id, new RentalShareRequest(flat.Id, 60m, 6))).EnsureSuccessStatusCode();

        HttpResponseMessage response = await SetAsync(client, year, water.Id, new RentalShareRequest(cottage.Id, 50m, 8));
        Line stored = await StoredLineAsync(factory, year, water.Id);

        await ItShouldBeRefused(response, HttpStatusCode.BadRequest, "Budget.InvalidRentalShare");
        stored.RentalShares.ShouldHaveSingleItem().RentalUnitId.ShouldBe(new RentalUnitId(flat.Id));
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public async Task AMonthThatIsNotAMonthOfTheYearIsRefused(int month)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 30m, month));

        await ItShouldBeRefused(response, HttpStatusCode.BadRequest, "Budget.InvalidMonth");
        await ItShouldStoreNothing(factory, year, water.Id);
    }

    [Test]
    public async Task AShareFromAFrozenMonthIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await SetAsync(client, year, water.Id, new RentalShareRequest(unit.Id, 30m, 4));

        await ItShouldBeRefused(response, HttpStatusCode.UnprocessableEntity, "Budget.RentalShareMonthFrozen");
        await ItShouldStoreNothing(factory, year, water.Id);
    }

    [Test]
    public async Task AnIncomeLineCannotHaveARentalShare()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto rent = await SetUpLineAsync(factory, client, year, LineDirection.Income);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await SetAsync(client, year, rent.Id, new RentalShareRequest(unit.Id, 30m, 6));

        await ItShouldBeRefused(response, HttpStatusCode.UnprocessableEntity, "Budget.RentalShareNotExpense");
        await ItShouldStoreNothing(factory, year, rent.Id);
    }

    [Test]
    public async Task ARentalUnitThatDoesNotExistIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpLineAsync(factory, client, year, LineDirection.Expense);

        HttpResponseMessage response = await SetAsync(client, year, water.Id, new RentalShareRequest(Guid.NewGuid(), 30m, 6));

        await ItShouldBeRefused(response, HttpStatusCode.UnprocessableEntity, "RentalUnit.NotFound");
        await ItShouldStoreNothing(factory, year, water.Id);
    }

    [Test]
    public async Task AYearWithNoBudgetAnswersNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await SetAsync(client, year, Guid.NewGuid(), new RentalShareRequest(unit.Id, 30m, 6));

        await ItShouldBeRefused(response, HttpStatusCode.NotFound, "Budget.NotFound");
    }

    [Test]
    public async Task ALineTheBudgetDoesNotHaveAnswersNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpLineAsync(factory, client, year, LineDirection.Expense);
        RentalUnitDto unit = await AddUnitAsync(client);

        HttpResponseMessage response = await SetAsync(client, year, Guid.NewGuid(), new RentalShareRequest(unit.Id, 30m, 6));

        await ItShouldBeRefused(response, HttpStatusCode.NotFound, "Budget.LineNotFound");
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffTheEndpointAnswersNotFound()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" }, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await SetAsync(client, year, Guid.NewGuid(), new RentalShareRequest(Guid.NewGuid(), 30m, 6));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task ItShouldBeRefused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        string body = await response.Content.ReadAsStringAsync(Cancellation);
        body.ShouldContain(code);
    }

    private static async Task ItShouldStoreNothing(PostgresTestWebApplicationFactory factory, int year, Guid lineId) =>
        (await StoredLineAsync(factory, year, lineId)).RentalShares.ShouldBeEmpty();

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, int year, Guid lineId, RentalShareRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/rental-shares", request, Cancellation);

    private static async Task<RentalUnitDto> AddUnitAsync(HttpClient client)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation))!;
    }

    private static async Task<LineDto> SetUpLineAsync(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        LineDirection direction)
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
            displayName: "Rental Share Member");

        HttpResponseMessage lineResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                home.Id,
                direction == LineDirection.Expense ? "Water" : "Rent received",
                direction,
                LineType.Fixed,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        lineResponse.EnsureSuccessStatusCode();
        return (await lineResponse.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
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
