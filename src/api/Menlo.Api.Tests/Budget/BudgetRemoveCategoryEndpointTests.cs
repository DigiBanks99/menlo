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
/// <c>DELETE /api/budgets/{year}/categories/{categoryId}</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetRemoveCategoryEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // The database is shared by the whole test session and holds one budget per year, so each test takes years no
    // other test uses
    private static int _lastYear = Random.Shared.Next(9100, 9800);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberRemovesAnEmptyCategory()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        CategoryDto school = await AddCategoryAsync(client, year, new AddCategoryRequest("School"));

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/categories/{home.Id}", Cancellation);

        ItShouldAnswerNoContent();
        await ItShouldRemoveItForGood();

        void ItShouldAnswerNoContent() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        async Task ItShouldRemoveItForGood() => (await GetBudgetAsync(client, year)).Categories
            .ShouldHaveSingleItem().Id.ShouldBe(school.Id);
    }

    [Test]
    public async Task AMemberRemovesASubcategoryAndThenItsParent()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        CategoryDto electricity = await AddCategoryAsync(client, year, new AddCategoryRequest("Electricity", home.Id));

        HttpResponseMessage child = await client.DeleteAsync($"/api/budgets/{year}/categories/{electricity.Id}", Cancellation);
        HttpResponseMessage parent = await client.DeleteAsync($"/api/budgets/{year}/categories/{home.Id}", Cancellation);

        ItShouldRemoveTheSubcategory();
        ItShouldThenRemoveTheParent();
        await ItShouldLeaveAnEmptyBudget();

        void ItShouldRemoveTheSubcategory() => child.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldThenRemoveTheParent() => parent.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        async Task ItShouldLeaveAnEmptyBudget() => (await GetBudgetAsync(client, year)).Categories.ShouldBeEmpty();
    }

    [Test]
    public async Task AMemberRemovesACategoryWithSubcategories()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        await AddCategoryAsync(client, year, new AddCategoryRequest("Electricity", home.Id));

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/categories/{home.Id}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefusedAsNotEmpty();
        await ItShouldLeaveTheTreeAsItWas();

        void ItShouldBeRefusedAsNotEmpty() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotEmpty"));

        async Task ItShouldLeaveTheTreeAsItWas() => (await GetBudgetAsync(client, year)).Categories
            .ShouldHaveSingleItem().Children.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AMemberRemovesACategoryThatHasLines()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto water = await AddCategoryAsync(client, year, new AddCategoryRequest("Water"));
        User wilma = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");
        (await client.PostAsJsonAsync($"/api/budgets/{year}/lines", new AddLineRequest(
            water.Id,
            "Municipal water",
            LineDirection.Expense,
            LineType.Variable,
            [new PayerDto(wilma.Id.Value, 100)],
            new BeneficiaryDto(Household: true)), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/categories/{water.Id}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefusedAsNotEmpty();
        await ItShouldKeepTheCategory();

        void ItShouldBeRefusedAsNotEmpty() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotEmpty"));

        async Task ItShouldKeepTheCategory() => (await GetBudgetAsync(client, year)).Categories.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AMemberRemovesACategoryTheBudgetDoesNotHave()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        int otherYear = await CreateBudgetAsync(client);
        CategoryDto elsewhere = await AddCategoryAsync(client, otherYear, new AddCategoryRequest("Home"));

        HttpResponseMessage unknown = await client.DeleteAsync($"/api/budgets/{year}/categories/{Guid.NewGuid()}", Cancellation);
        using JsonDocument unknownProblem = await ReadProblemAsync(unknown);
        HttpResponseMessage otherBudgets = await client.DeleteAsync($"/api/budgets/{year}/categories/{elsewhere.Id}", Cancellation);

        ItShouldFindNoSuchCategory();
        ItShouldFindNoneInAnotherBudget();
        await ItShouldLeaveTheOtherBudgetAlone();

        void ItShouldFindNoSuchCategory() => unknown.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => unknownProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotFound"));

        void ItShouldFindNoneInAnotherBudget() => otherBudgets.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        async Task ItShouldLeaveTheOtherBudgetAlone() => (await GetBudgetAsync(client, otherYear)).Categories.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AMemberRemovesACategoryFromAYearThatHasNoBudget()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = Interlocked.Increment(ref _lastYear);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/categories/{Guid.NewGuid()}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldFindNoBudget();

        void ItShouldFindNoBudget() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound"));
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(onClient);
        CategoryDto home = await AddCategoryAsync(onClient, year, new AddCategoryRequest("Home"));
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await offClient.DeleteAsync($"/api/budgets/{year}/categories/{home.Id}", Cancellation);

        ItShouldNotRemoveTheCategory();
        await ItShouldKeepTheCategory();

        void ItShouldNotRemoveTheCategory() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        async Task ItShouldKeepTheCategory() => (await GetBudgetAsync(onClient, year)).Categories.ShouldHaveSingleItem();
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInRemovesACategory()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/2027/categories/{Guid.NewGuid()}", Cancellation);

        ItShouldTurnThemAway();

        void ItShouldTurnThemAway() => response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<int> CreateBudgetAsync(HttpClient client)
    {
        int year = Interlocked.Increment(ref _lastYear);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return year;
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, AddCategoryRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<BudgetDto> GetBudgetAsync(HttpClient client, int year) =>
        (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Json, Cancellation)).ShouldNotBeNull();

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
}
