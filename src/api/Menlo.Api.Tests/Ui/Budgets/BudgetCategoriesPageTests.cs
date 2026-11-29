using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The budget page's category rows and the inline form that adds a category, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetCategoriesPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    // The database is shared by the whole test session and holds one budget per year, so each test takes a year no
    // other test uses
    private static int _lastYear = Random.Shared.Next(3000, 5900);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static int UnusedYear() => Interlocked.Increment(ref _lastYear);

    private static async Task<CategoryDto> AddAsync(HttpClient client, int year, string name, Guid? parentId = null)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name, parentId), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
    }

    private async Task<BudgetSession> BudgetAsync()
    {
        int year = UnusedYear();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return new BudgetSession(factory, client, year);
    }

    // An app with the budget on and a budget for the year, and a client signed in to it
    private sealed class BudgetSession(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }

    [Test]
    public async Task AMemberOpensABudgetWithCategories()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        await AddAsync(client, year, "Water", home.Id);
        await AddAsync(client, year, "Electricity", home.Id);
        await AddAsync(client, year, "Insurance");

        HttpResponseMessage response = await client.GetAsync($"/budgets?year={year}", Cancellation);
        IHtmlDocument document = await response.DocumentAsync();
        IElement[] rows = [.. document.ByTestId("budget-grid").QuerySelectorAll("tbody tr")];

        ItShouldShowARowPerCategoryWithChildrenUnderTheirParent();
        ItShouldIndentOnlySubcategories();
        ItShouldOfferToAddASubcategoryOnlyToTopLevelCategories();
        ItShouldNotShowTheEmptyState();
        ItShouldKeepAColumnPerMonthAndTheYearInEachRow();
        ItShouldOfferEachTopLevelCategoryAsAParent();

        void ItShouldShowARowPerCategoryWithChildrenUnderTheirParent() => rows
            .Select(r => r.ByTestId("budget-category-name").TextContent.Trim())
            .ShouldBe(["Home", "Electricity", "Water", "Insurance"]);

        void ItShouldIndentOnlySubcategories() => rows
            .Select(r => r.GetAttribute("data-level"))
            .ShouldBe(["top", "child", "child", "top"]);

        void ItShouldOfferToAddASubcategoryOnlyToTopLevelCategories()
        {
            rows.Select(r => r.FindByTestId("budget-category-add-child") is not null).ShouldBe([true, false, false, true]);

            IElement add = rows[0].ByTestId("budget-category-add-child");
            add.ShouldSatisfyAllConditions(
                a => a.GetAttribute("aria-label").ShouldBe("Add a subcategory to Home"),
                a => a.GetAttribute("hx-get").ShouldBe($"/budgets/{year}/categories/new?parentId={home.Id}"),
                a => a.GetAttribute("hx-target").ShouldBe("#budget-category-form"),
                a => a.GetAttribute("hx-swap").ShouldBe("outerHTML"));
        }

        void ItShouldNotShowTheEmptyState() => document.FindByTestId("budget-grid-empty").ShouldBeNull();

        void ItShouldKeepAColumnPerMonthAndTheYearInEachRow() => rows.ShouldAllBe(r => r.QuerySelectorAll("td").Length == 13);

        void ItShouldOfferEachTopLevelCategoryAsAParent()
        {
            IHtmlSelectElement parent = (IHtmlSelectElement)document.ByTestId("category-parent");
            parent.Options.Select(o => o.Text).ShouldBe(["No parent (top level)", "Home", "Insurance"]);
            parent.Value.ShouldBeEmpty();
        }
    }

    [Test]
    public async Task AMemberAddsATopLevelCategory()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/categories", [new("name", "  Groceries "), new("parentId", "")]);
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        ItShouldStoreTheCategoryTopLevel();
        ItShouldSayItWasAdded();
        ItShouldAskTheFrameToReload();

        void ItShouldStoreTheCategoryTopLevel() => response.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            () => stored.Categories.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                c => c.Name.ShouldBe("Groceries"),
                c => c.ParentId.ShouldBeNull()));

        void ItShouldSayItWasAdded() => triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Added Groceries.");

        void ItShouldAskTheFrameToReload() => triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
    }

    [Test]
    public async Task AMemberAddsASubcategory()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/categories", [new("name", "Water"), new("parentId", home.Id.ToString())]);
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;

        ItShouldStoreTheCategoryUnderItsParent();

        void ItShouldStoreTheCategoryUnderItsParent() => response.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            () => stored.Categories.ShouldHaveSingleItem().Children.ShouldHaveSingleItem().Name.ShouldBe("Water"));
    }

    [Test]
    [Arguments("   ", "A category needs a name, of at most 100 characters.")]
    [Arguments("home", "There is already a category called \"home\" here.")]
    public async Task AMemberAddsACategoryWithAnUnusableName(string name, string message)
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        await AddAsync(client, year, "Home");

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/categories", [new("name", name), new("parentId", "")]);
        IHtmlDocument document = await response.DocumentAsync();
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;

        ItShouldShowTheFormAgainWithTheReason();
        ItShouldKeepWhatWasTyped();
        ItShouldNotAddAnything();

        void ItShouldShowTheFormAgainWithTheReason() => document.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            () => document.ByTestId("error-category-name").TextContent.Trim().ShouldBe(message),
            () => document.ByTestId("category-name").GetAttribute("aria-invalid").ShouldBe("true"));

        void ItShouldKeepWhatWasTyped() => document.ByTestId("category-name").GetAttribute("value").ShouldBe(name);

        void ItShouldNotAddAnything() => stored.Categories.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AMemberAddsACategoryUnderASubcategory()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        CategoryDto water = await AddAsync(client, year, "Water", home.Id);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/categories", [new("name", "Geyser"), new("parentId", water.Id.ToString())]);
        IHtmlDocument document = await response.DocumentAsync();

        ItShouldRefuseAThirdLevelOnTheParent();

        void ItShouldRefuseAThirdLevelOnTheParent() => document.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            () => document.ByTestId("error-category-parent").TextContent.ShouldContain("at most two deep"));
    }

    [Test]
    [Arguments("not-an-id", "Choose one of the budget's categories, or none.")]
    [Arguments("00000000-0000-0000-0000-000000000001", "The budget has no such category.")]
    public async Task AMemberAddsACategoryUnderSomethingThatIsNotACategory(string parentId, string message)
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/categories", [new("name", "Water"), new("parentId", parentId)]);
        IHtmlDocument document = await response.DocumentAsync();

        ItShouldShowTheReasonOnTheParent();

        void ItShouldShowTheReasonOnTheParent() => document.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            () => document.ByTestId("error-category-parent").TextContent.Trim().ShouldBe(message));
    }

    [Test]
    public async Task AMemberAddsACategoryToAYearWithNoBudget()
    {
        int year = UnusedYear();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/categories", [new("name", "Home")]);
        IHtmlDocument document = await response.DocumentAsync();

        ItShouldSayTheYearHasNoBudgetOnTheForm();

        void ItShouldSayTheYearHasNoBudgetOnTheForm() => document.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            () => document.ByTestId("budget-category-form-error").TextContent.Trim().ShouldBe($"{year} has no budget."));
    }

    [Test]
    public async Task AMemberAsksForTheFormUnderACategory()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/new?parentId={home.Id}");
        IHtmlDocument document = await response.DocumentAsync();
        HttpResponseMessage unknown = await client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/new?parentId={Guid.NewGuid()}");
        IHtmlDocument unknownDocument = await unknown.DocumentAsync();
        HttpResponseMessage noBudget = await client.HtmxAsync(HttpMethod.Get, $"/budgets/{UnusedYear()}/categories/new");

        ItShouldChooseTheCategoryAsTheParent();
        ItShouldLeaveAnUnknownParentUnchosen();
        ItShouldFindNoFormForAYearWithNoBudget();

        void ItShouldChooseTheCategoryAsTheParent() => document.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.OK),
            () => document.ByTestId("budget-category-form").GetAttribute("id").ShouldBe("budget-category-form"),
            () => ((IHtmlSelectElement)document.ByTestId("category-parent")).Value.ShouldBe(home.Id.ToString()));

        void ItShouldLeaveAnUnknownParentUnchosen() => ((IHtmlSelectElement)unknownDocument.ByTestId("category-parent")).Value.ShouldBeEmpty();

        void ItShouldFindNoFormForAYearWithNoBudget() => noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);

        HttpResponseMessage add = await client.HtmxAsync(HttpMethod.Post, "/budgets/2031/categories", [new("name", "Home")]);
        HttpResponseMessage form = await client.HtmxAsync(HttpMethod.Get, "/budgets/2031/categories/new");

        ItShouldNotFindEither();

        void ItShouldNotFindEither() => new[] { add, form }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }
}
