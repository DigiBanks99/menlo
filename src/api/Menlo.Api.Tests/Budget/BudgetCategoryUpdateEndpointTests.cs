using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>PATCH /api/budgets/{year}/categories/{id}</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetCategoryUpdateEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberRenamesACategory()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto water = await AddCategoryAsync(client, year, "Water", home.Id);

        HttpResponseMessage response = await PatchAsync(client, year, home.Id, """{ "name": "  House " }""");
        CategoryDto? renamed = await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation);

        ItShouldAnswerWithTheCategory();
        await ItShouldKeepItsIdentityAndPlace();

        void ItShouldAnswerWithTheCategory() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => renamed.ShouldNotBeNull().ShouldSatisfyAllConditions(
                c => c.Id.ShouldBe(home.Id),
                c => c.Name.ShouldBe("House"),
                c => c.ParentId.ShouldBeNull(),
                c => c.Children.ShouldHaveSingleItem().Id.ShouldBe(water.Id)));

        async Task ItShouldKeepItsIdentityAndPlace() =>
            (await GetBudgetAsync(client, year)).Categories.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                c => c.Id.ShouldBe(home.Id),
                c => c.Name.ShouldBe("House"),
                c => c.Children.ShouldHaveSingleItem().Name.ShouldBe("Water"));
    }

    [Test]
    public async Task AMemberMovesACategoryUnderAnotherAndBackToTheTopLevel()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto water = await AddCategoryAsync(client, year, "Water");

        HttpResponseMessage under = await PatchAsync(client, year, water.Id, $$"""{ "parentId": "{{home.Id}}" }""");
        CategoryDto? moved = await under.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation);
        BudgetDto afterMove = await GetBudgetAsync(client, year);
        HttpResponseMessage back = await PatchAsync(client, year, water.Id, """{ "parentId": null }""");
        BudgetDto afterBack = await GetBudgetAsync(client, year);

        ItShouldMoveItUnderTheParent();
        ItShouldMoveItBackToTheTopLevel();

        void ItShouldMoveItUnderTheParent() => under.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => moved.ShouldNotBeNull().ParentId.ShouldBe(home.Id),
            _ => moved!.Id.ShouldBe(water.Id),
            _ => afterMove.Categories.ShouldHaveSingleItem().Children.ShouldHaveSingleItem().Id.ShouldBe(water.Id));

        void ItShouldMoveItBackToTheTopLevel() => back.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => afterBack.Categories.Select(c => c.Id).ShouldBe([home.Id, water.Id]));
    }

    [Test]
    public async Task AMemberChangesACategoryWithAnEmptyBody()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto water = await AddCategoryAsync(client, year, "Water", home.Id);

        HttpResponseMessage response = await PatchAsync(client, year, water.Id, "{}");
        CategoryDto? unchanged = await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation);

        ItShouldChangeNothing();

        void ItShouldChangeNothing() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => unchanged.ShouldNotBeNull().ShouldSatisfyAllConditions(
                c => c.Name.ShouldBe("Water"),
                c => c.ParentId.ShouldBe(home.Id)));
    }

    [Test]
    public async Task AMemberMovesACategoryWithSubcategoriesUnderAnother()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto school = await AddCategoryAsync(client, year, "School");
        await AddCategoryAsync(client, year, "Water", home.Id);

        HttpResponseMessage response = await PatchAsync(client, year, home.Id, $$"""{ "parentId": "{{school.Id}}" }""");
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldLeaveTheTreeAsItWas();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryHasChildren"));

        async Task ItShouldLeaveTheTreeAsItWas() => (await GetBudgetAsync(client, year)).Categories
            .Select(c => (c.Name, c.Children.Count)).ShouldBe([("Home", 1), ("School", 0)]);
    }

    [Test]
    public async Task AMemberMovesACategoryUnderOneThatHasLines()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto school = await AddCategoryAsync(client, year, "School");
        CategoryDto fees = await AddCategoryAsync(client, year, "Fees", school.Id);
        await AddLineAsync(factory, client, year, home.Id);

        HttpResponseMessage response = await PatchAsync(client, year, fees.Id, $$"""{ "parentId": "{{home.Id}}" }""");
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldLeaveTheTreeAsItWas();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryHasLines"));

        async Task ItShouldLeaveTheTreeAsItWas() => (await GetBudgetAsync(client, year)).Categories
            .Select(c => (c.Name, c.Children.Count)).ShouldBe([("Home", 0), ("School", 1)]);
    }

    [Test]
    public async Task AMemberMovesACategoryUnderASubcategory()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto water = await AddCategoryAsync(client, year, "Water", home.Id);
        CategoryDto school = await AddCategoryAsync(client, year, "School");

        HttpResponseMessage response = await PatchAsync(client, year, school.Id, $$"""{ "parentId": "{{water.Id}}" }""");
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefusedAsAThirdLevel();

        void ItShouldBeRefusedAsAThirdLevel() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryTooDeep"));
    }

    [Test]
    public async Task AMemberMovesACategoryUnderItselfOrUnderOneTheBudgetDoesNotHave()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        int otherYear = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto elsewhere = await AddCategoryAsync(client, otherYear, "Elsewhere");

        HttpResponseMessage itself = await PatchAsync(client, year, home.Id, $$"""{ "parentId": "{{home.Id}}" }""");
        using JsonDocument itselfProblem = await ReadProblemAsync(itself);
        HttpResponseMessage unknown = await PatchAsync(client, year, home.Id, $$"""{ "parentId": "{{Guid.NewGuid()}}" }""");
        using JsonDocument unknownProblem = await ReadProblemAsync(unknown);
        HttpResponseMessage otherBudgets = await PatchAsync(client, year, home.Id, $$"""{ "parentId": "{{elsewhere.Id}}" }""");

        ItShouldRefuseItself();
        ItShouldRefuseAnUnknownParent();
        ItShouldRefuseAnotherBudgetsCategory();

        void ItShouldRefuseItself() => itself.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => itselfProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryOwnParent"));

        void ItShouldRefuseAnUnknownParent() => unknown.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => unknownProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotFound"));

        void ItShouldRefuseAnotherBudgetsCategory() => otherBudgets.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async Task AMemberChangesACategoryToASiblingsName()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");
        CategoryDto school = await AddCategoryAsync(client, year, "School");
        CategoryDto insurance = await AddCategoryAsync(client, year, "Insurance");
        await AddCategoryAsync(client, year, "insurance", home.Id);

        HttpResponseMessage rename = await PatchAsync(client, year, school.Id, """{ "name": "HOME" }""");
        using JsonDocument problem = await ReadProblemAsync(rename);
        HttpResponseMessage move = await PatchAsync(client, year, insurance.Id, $$"""{ "parentId": "{{home.Id}}" }""");

        ItShouldRefuseATakenName();
        ItShouldRefuseAMoveToWhereTheNameIsTaken();

        void ItShouldRefuseATakenName() => rename.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNameTaken"));

        void ItShouldRefuseAMoveToWhereTheNameIsTaken() => move.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task AMemberRenamesACategoryWithoutAName(string name)
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");

        HttpResponseMessage response = await PatchAsync(client, year, home.Id, $$"""{ "name": "{{name}}" }""");
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();
        await ItShouldKeepTheName();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidCategoryName"));

        async Task ItShouldKeepTheName() => (await GetBudgetAsync(client, year)).Categories.ShouldHaveSingleItem().Name.ShouldBe("Home");
    }

    [Test]
    public async Task AMemberRenamesACategoryToANameTooLong()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");

        HttpResponseMessage response = await PatchAsync(client, year, home.Id, $$"""{ "name": "{{new string('a', 101)}}" }""");

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMemberChangesACategoryTheBudgetDoesNotHave()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        int otherYear = await CreateBudgetAsync(client);
        CategoryDto elsewhere = await AddCategoryAsync(client, otherYear, "Elsewhere");

        HttpResponseMessage unknown = await PatchAsync(client, year, Guid.NewGuid(), """{ "name": "Home" }""");
        using JsonDocument problem = await ReadProblemAsync(unknown);
        HttpResponseMessage otherBudgets = await PatchAsync(client, year, elsewhere.Id, """{ "name": "Home" }""");

        ItShouldFindNoCategory();
        ItShouldNotReachAnotherBudgetsCategory();

        void ItShouldFindNoCategory() => unknown.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryNotFound"));

        void ItShouldNotReachAnotherBudgetsCategory() => otherBudgets.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task AMemberChangesACategoryInAYearThatHasNoBudget()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await PatchAsync(client, TestYears.Next(), Guid.NewGuid(), """{ "name": "Home" }""");
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldFindNoBudget();

        void ItShouldFindNoBudget() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound"));
    }

    [Test]
    public async Task AMemberChangesACategoryWithoutABody()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(client);
        CategoryDto home = await AddCategoryAsync(client, year, "Home");

        HttpResponseMessage response = await PatchAsync(client, year, home.Id, "");

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = await CreateBudgetAsync(onClient);
        CategoryDto home = await AddCategoryAsync(onClient, year, "Home");
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await PatchAsync(offClient, year, home.Id, """{ "name": "House" }""");

        ItShouldNotRename();
        await ItShouldKeepTheName();

        void ItShouldNotRename() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        async Task ItShouldKeepTheName() => (await GetBudgetAsync(onClient, year)).Categories.ShouldHaveSingleItem().Name.ShouldBe("Home");
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInChangesACategory()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await PatchAsync(client, 2027, Guid.NewGuid(), """{ "name": "House" }""");

        ItShouldTurnThemAway();

        void ItShouldTurnThemAway() => response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task AddLineAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year, Guid categoryId)
    {
        User wilma = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");
        (await client.PostAsJsonAsync($"/api/budgets/{year}/lines", new AddLineRequest(
            categoryId,
            "Municipal water",
            LineDirection.Expense,
            LineType.Variable,
            [new PayerDto(wilma.Id.Value, 100)],
            new BeneficiaryDto(Household: true)), Cancellation)).EnsureSuccessStatusCode();
    }

    private static async Task<int> CreateBudgetAsync(HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return year;
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, string name, Guid? parentId = null)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest(name, parentId), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> PatchAsync(HttpClient client, int year, Guid id, string body) =>
        client.PatchAsync(
            $"/api/budgets/{year}/categories/{id}",
            new StringContent(body, Encoding.UTF8, "application/json"),
            Cancellation);

    private static async Task<BudgetDto> GetBudgetAsync(HttpClient client, int year) =>
        (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Json, Cancellation)).ShouldNotBeNull();

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
}
