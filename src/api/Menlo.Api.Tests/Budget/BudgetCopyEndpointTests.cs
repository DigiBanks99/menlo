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
/// <c>POST /api/budgets/{year}/copy</c> against a real PostgreSQL database, with the current month pinned to January
/// of the year copied.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetCopyEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset JanuaryOf(int year) => new(year, 1, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberCopiesABudgetToNextYear()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 1, water.Id, 300m)).EnsureSuccessStatusCode();
        (await CommitAsync(client, year, 8, water.Id, 340m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        BudgetDto? copied = await response.Content.ReadFromJsonAsync<BudgetDto>(Json, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year + 1);
        PlanDto thisYear = await GetPlanAsync(client, year);
        Line stored = (await StoredBudgetAsync(factory, year + 1)).Lines.Single();

        ItShouldCreateNextYear();
        ItShouldPointToNextYearsBudget();
        ItShouldHaveTheSameCategories();
        ItShouldPlanTheLineAtDecembersBaselineAllYear();
        ItShouldPointTheLineAtTheLineItCameFrom();
        ItShouldLeaveThisYearAsItWas();

        void ItShouldCreateNextYear() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Created),
            _ => copied.ShouldNotBeNull().Year.ShouldBe(year + 1));

        void ItShouldPointToNextYearsBudget() =>
            response.Headers.Location.ShouldBe(new Uri($"/api/budgets/{year + 1}", UriKind.Relative));

        void ItShouldHaveTheSameCategories() => copied!.Categories.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(c => c.Name.ShouldBe(home.Name), c => c.Id.ShouldNotBe(home.Id));

        void ItShouldPlanTheLineAtDecembersBaselineAllYear() => plan.Categories.Single().Lines.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                l => l.Name.ShouldBe("Water"),
                l => l.Months.ShouldAllBe(amount => amount == 340m),
                l => l.Months.Count.ShouldBe(12));

        void ItShouldPointTheLineAtTheLineItCameFrom() => stored.CopiedFromLineId.ShouldNotBeNull().Value.ShouldBe(water.Id);

        void ItShouldLeaveThisYearAsItWas() => thisYear.Categories.Single().Lines.Single().Months
            .ShouldBe([300m, 300m, 300m, 300m, 300m, 300m, 300m, 340m, 340m, 340m, 340m, 340m]);
    }

    [Test]
    public async Task CopyingWhenNextYearHasABudgetIsRefusedWith409()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year + 1), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        string problem = await response.Content.ReadAsStringAsync(Cancellation);
        BudgetDto? next = await (await client.GetAsync($"/api/budgets/{year + 1}", Cancellation))
            .Content.ReadFromJsonAsync<BudgetDto>(Json, Cancellation);

        ItShouldBeRefused();
        ItShouldLeaveNextYearAsItWas();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.ShouldContain("Budget.YearTaken"));

        void ItShouldLeaveNextYearAsItWas() => next.ShouldNotBeNull().Categories.ShouldBeEmpty();
    }

    [Test]
    public async Task CopyingAYearWithoutABudgetAnswers404()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        HttpResponseMessage next = await client.GetAsync($"/api/budgets/{year + 1}", Cancellation);

        ItShouldNotFindIt();
        ItShouldMakeNothing();

        void ItShouldNotFindIt() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldMakeNothing() => next.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheLastBudgetYearCanNotBeCopiedAndAnswers400()
    {
        int year = TestYears.LastBudgetYear;
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        // An earlier run on a reused database may have made it already
        await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation);

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        string problem = await response.Content.ReadAsStringAsync(Cancellation);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => problem.ShouldContain("Budget.InvalidYear"));
    }

    [Test]
    public async Task WhileTheBudgetFeatureIsOffTheEndpointAnswers404()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.PostAsync("/api/budgets/2027/copy", content: null, Cancellation);

        ItShouldNotFindIt();

        void ItShouldNotFindIt() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheChecklistListsTheEventLinesAndTheLinesPlannedAtR0AllYear()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water) = await SetUpHomeAsync(factory, client, year);
        LineDto service = await AddLineAsync(factory, client, year, home, "Car service", LineType.Event);
        LineDto levy = await AddLineAsync(factory, client, year, home, "Old levy", LineType.Fixed);
        (await CommitAsync(client, year, 1, water.Id, 300m)).EnsureSuccessStatusCode();
        (await CommitAsync(client, year, 1, levy.Id, 0m)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/copy-checklist", Cancellation);
        CopyChecklistDto? checklist = await response.Content.ReadFromJsonAsync<CopyChecklistDto>(Json, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        checklist.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.EventLines.ShouldHaveSingleItem().ShouldBe(new CopyChecklistLineDto(service.Id, "Car service", "Home")),
            c => c.ZeroLines.ShouldHaveSingleItem().ShouldBe(new CopyChecklistLineDto(levy.Id, "Old levy", "Home")));
    }

    [Test]
    public async Task AKeptEventLineCarriesItsAmountsAndADismissedOneAndAllYearR0LinesAreLeftBehind()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water) = await SetUpHomeAsync(factory, client, year);
        LineDto service = await AddLineAsync(factory, client, year, home, "Car service", LineType.Event);
        LineDto holiday = await AddLineAsync(factory, client, year, home, "Holiday", LineType.Event);
        LineDto levy = await AddLineAsync(factory, client, year, home, "Old levy", LineType.Fixed);
        (await CommitAsync(client, year, 1, water.Id, 300m)).EnsureSuccessStatusCode();
        (await CommitAsync(client, year, 1, levy.Id, 0m)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{service.Id}/event-amounts/9", new EventAmountRequest(2400m), Cancellation))
            .EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{holiday.Id}/event-amounts/12", new EventAmountRequest(9000m), Cancellation))
            .EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/copy",
            new CopyBudgetRequest(null, [new CopyEventLineChoiceDto(service.Id, true), new CopyEventLineChoiceDto(holiday.Id, false)], DismissZeroLines: true),
            Cancellation);
        Menlo.Lib.Budget.Entities.Budget stored = await StoredBudgetAsync(factory, year + 1);
        Line keptService = stored.Lines.Single(l => l.Name == "Car service");

        ItShouldCreateNextYear();
        ItShouldKeepTheWaterAndTheKeptEventLineOnly();
        ItShouldCarryTheEventAmount();
        ItShouldPlanTheEventAmountOnlyInItsMonth();

        void ItShouldCreateNextYear() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldKeepTheWaterAndTheKeptEventLineOnly() => stored.Lines.Select(l => l.Name)
            .ShouldBe(["Water", "Car service"], ignoreOrder: true);

        void ItShouldCarryTheEventAmount() => keptService.EventAmounts.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.Month.ShouldBe(9), e => e.Amount.Amount.ShouldBe(2400m));

        void ItShouldPlanTheEventAmountOnlyInItsMonth() => keptService.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]);
    }

    [Test]
    public async Task WithNoChoicesEveryLineCarries()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, _) = await SetUpHomeAsync(factory, client, year);
        await AddLineAsync(factory, client, year, home, "Car service", LineType.Event);

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        Menlo.Lib.Budget.Entities.Budget stored = await StoredBudgetAsync(factory, year + 1);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        stored.Lines.Count.ShouldBe(2);
    }

    [Test]
    public async Task AChoiceForAnUnknownLineAnswers404AndALineThatIsNotAnEventLineAnswers400AndNothingIsCopied()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage unknown = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/copy", new CopyBudgetRequest(null, [new CopyEventLineChoiceDto(Guid.NewGuid(), false)]), Cancellation);
        HttpResponseMessage notEvent = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/copy", new CopyBudgetRequest(null, [new CopyEventLineChoiceDto(water.Id, false)]), Cancellation);
        HttpResponseMessage next = await client.GetAsync($"/api/budgets/{year + 1}", Cancellation);

        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        notEvent.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        next.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task<LineDto> AddLineAsync(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        CategoryDto category,
        string name,
        LineType lineType)
    {
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Copy Member");
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                category.Id,
                name,
                LineDirection.Expense,
                lineType,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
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
            displayName: "Budget Copy Member");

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

    private static async Task<Menlo.Lib.Budget.Entities.Budget> StoredBudgetAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
    }
}
