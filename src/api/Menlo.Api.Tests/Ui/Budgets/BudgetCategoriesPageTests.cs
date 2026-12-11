using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The budget page's category rows, the lines under them, and the inline form that adds a category, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetCategoriesPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static async Task<CategoryDto> AddAsync(HttpClient client, int year, string name, Guid? parentId = null)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name, parentId), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
    }

    private async Task<BudgetSession> BudgetAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return new BudgetSession(factory, client, year);
    }

    // An app with the budget on and a budget for the year, and a client signed in to it
    private sealed class BudgetSession(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public PostgresTestWebApplicationFactory Factory => factory;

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
        CategoryDto water = await AddAsync(client, year, "Water", home.Id);
        await AddAsync(client, year, "Electricity", home.Id);
        await AddAsync(client, year, "Insurance");

        HttpResponseMessage response = await client.GetAsync($"/budgets?year={year}&panel=year&open=all", Cancellation);
        IHtmlDocument document = await response.DocumentAsync();
        IElement[] rows = [.. document.ByTestId("budget-grid").QuerySelectorAll("tbody tr[data-testid='budget-category-row']")];
        IHtmlDocument homeForm = await (await client.GetAsync($"/budgets?year={year}&edit={home.Id}", Cancellation)).DocumentAsync();
        IHtmlDocument waterForm = await (await client.GetAsync($"/budgets?year={year}&edit={water.Id}", Cancellation)).DocumentAsync();

        ItShouldShowARowPerCategoryWithChildrenUnderTheirParent();
        ItShouldIndentOnlySubcategories();
        ItShouldOfferToAddASubcategoryOnlyInTheFormOfATopLevelCategory();
        ItShouldNotShowTheEmptyState();
        ItShouldKeepTheAddFormInYearToolsAndNotUnderTheGrid();
        ItShouldKeepAColumnPerMonthAndTheYearInEachRow();
        ItShouldOfferEachTopLevelCategoryAsAParent();

        void ItShouldShowARowPerCategoryWithChildrenUnderTheirParent() => rows
            .Select(r => r.ByTestId("budget-category-name").TextContent.Trim())
            .ShouldBe(["Home", "Electricity", "Water", "Insurance"]);

        void ItShouldIndentOnlySubcategories() => rows
            .Select(r => r.GetAttribute("data-level"))
            .ShouldBe(["top", "child", "child", "top"]);

        void ItShouldOfferToAddASubcategoryOnlyInTheFormOfATopLevelCategory()
        {
            rows.Select(r => r.FindByTestId("budget-category-add-child")).ShouldAllBe(a => a == null);
            waterForm.FindByTestId("budget-category-add-child").ShouldBeNull();

            IElement add = homeForm.ByTestId("budget-category-add-child");
            add.ShouldSatisfyAllConditions(
                a => a.TextContent.Trim().ShouldBe("Add a subcategory to Home"),
                a => a.GetAttribute("hx-get").ShouldBe($"/budgets/{year}/categories/new?parentId={home.Id}"),
                a => a.GetAttribute("hx-target").ShouldBe("#budget-category-form"),
                a => a.GetAttribute("hx-swap").ShouldBe("outerHTML"));
        }

        void ItShouldNotShowTheEmptyState() => document.FindByTestId("budget-grid-empty").ShouldBeNull();

        void ItShouldKeepTheAddFormInYearToolsAndNotUnderTheGrid()
        {
            document.ByTestId("budget-year-tools").FindByTestId("budget-category-form").ShouldNotBeNull();
            document.ByTestId("budget-grid").FindByTestId("budget-category-form").ShouldBeNull();
        }

        void ItShouldKeepAColumnPerMonthAndTheYearInEachRow() => rows.ShouldAllBe(r => r.QuerySelectorAll("td").Length == 13);

        void ItShouldOfferEachTopLevelCategoryAsAParent()
        {
            IHtmlSelectElement parent = (IHtmlSelectElement)document.ByTestId("category-parent");
            parent.Options.Select(o => o.Text).ShouldBe(["No parent (top level)", "Home", "Insurance"]);
            parent.Value.ShouldBeEmpty();
        }
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, Guid categoryId, User payer, string name, LineDirection direction)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(categoryId, name, direction, LineType.Fixed, [new PayerDto(payer.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!;
    }

    [Test]
    public async Task AMemberSeesTheLinesAndTheirPlannedAmounts()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        User member = await UserApiTestData.ProvisionUserAsync(
            session.Factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Page Member");
        CategoryDto home = await AddAsync(client, year, "Home");
        CategoryDto water = await AddAsync(client, year, "Water", home.Id);
        CategoryDto salary = await AddAsync(client, year, "Salary");
        LineDto municipal = await AddLineAsync(client, year, water.Id, member, "Municipal water", LineDirection.Expense);
        LineDto pay = await AddLineAsync(client, year, salary.Id, member, "Pay", LineDirection.Income);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(7, [new LineAmountDto(municipal.Id, 2200m), new LineAmountDto(pay.Id, 45000m)]),
            Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.GetAsync($"/budgets?year={year}&panel=year&open=all", Cancellation);
        IHtmlDocument document = await response.DocumentAsync();
        IElement[] rows = [.. document.ByTestId("budget-grid").QuerySelectorAll("tbody tr")];
        IElement waterLine = rows[7];
        IElement payLine = rows[2];

        ItShouldPutEachLineUnderItsCategory();
        ItShouldShowTwelvePlannedAmountsAndTheYear();
        ItShouldShadeTheFrozenMonths();
        ItShouldMarkIncome();
        ItShouldNotLetACellBeEdited();

        void ItShouldPutEachLineUnderItsCategory()
        {
            rows.Select(r => r.GetAttribute("data-level")).ShouldBe(["section", "top", "line", "section-total", "section", "top", "child", "line", "section-total"]);
            waterLine.ByTestId("budget-line-name").TextContent.Trim().ShouldBe("Municipal water");
            waterLine.GetAttribute("data-under").ShouldBe("child");
            payLine.GetAttribute("data-under").ShouldBe("top");
        }

        void ItShouldShowTwelvePlannedAmountsAndTheYear()
        {
            waterLine.QuerySelectorAll("[data-testid=budget-line-amount]").Select(c => c.PlannedText())
                .ShouldBe(["R\u00a00.00", "R\u00a00.00", "R\u00a00.00", "R\u00a00.00", "R\u00a00.00", "R\u00a00.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00", "R\u00a02\u00a0200.00"]);
            waterLine.ByTestId("budget-line-total").TextContent.Trim().ShouldBe("R\u00a013\u00a0200.00");
            payLine.ByTestId("budget-line-total").TextContent.Trim().ShouldBe("R\u00a0270\u00a0000.00");
        }

        void ItShouldShadeTheFrozenMonths() => waterLine.QuerySelectorAll("td")
            .Select(c => c.GetAttribute("data-month"))
            .ShouldBe(["frozen", "frozen", "frozen", "frozen", "frozen", "frozen", "current", "ahead", "ahead", "ahead", "ahead", "ahead", "year"]);

        void ItShouldMarkIncome()
        {
            payLine.GetAttribute("data-direction").ShouldBe("income");
            waterLine.GetAttribute("data-direction").ShouldBe("expense");
        }

        void ItShouldNotLetACellBeEdited() => new[] { waterLine, payLine }
            .SelectMany(r => r.QuerySelectorAll("input, select, textarea, button, [contenteditable]"))
            .ShouldBeEmpty();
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
        int year = TestYears.Next();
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
        HttpResponseMessage noBudget = await client.HtmxAsync(HttpMethod.Get, $"/budgets/{TestYears.Next()}/categories/new");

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
    public async Task AMemberOpensACategorysMenu()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        CategoryDto water = await AddAsync(client, year, "Water", home.Id);
        await AddAsync(client, year, "Insurance");

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();
        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/{water.Id}/edit");
        IHtmlDocument panel = await response.DocumentAsync();
        IHtmlDocument homePanel = await (await client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/{home.Id}/edit")).DocumentAsync();
        IHtmlDocument waterForm = await (await client.GetAsync($"/budgets?year={year}&edit={water.Id}", Cancellation)).DocumentAsync();

        ItShouldKeepTheMenuInTheCategorysForm();
        ItShouldOpenAPanelNamedForTheCategory();
        ItShouldFillInTheNameAndParent();
        ItShouldOfferTheTopLevelCategoriesButNotItself();
        ItShouldSendTheChangesAndTheRemovalToTheCategory();

        void ItShouldKeepTheMenuInTheCategorysForm()
        {
            IElement[] menus = [.. page.ByTestId("budget-grid").QuerySelectorAll("[data-testid='budget-category-menu']")];
            menus.ShouldBeEmpty();
            IElement menu = waterForm.ByTestId("budget-category-menu");
            menu.ShouldSatisfyAllConditions(
                m => m.TextContent.Trim().ShouldBe("Rename, move or remove Water"),
                m => m.GetAttribute("hx-get").ShouldBe($"/budgets/{year}/categories/{water.Id}/edit"),
                m => m.GetAttribute("hx-target").ShouldBe("#mnl-panel-host"));
        }

        void ItShouldOpenAPanelNamedForTheCategory() => panel.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.OK),
            () => panel.ByTestId("budget-category-panel").LocalName.ShouldBe("dialog"),
            () => panel.ByTestId("budget-category-panel-title").TextContent.Trim().ShouldBe("Water"));

        void ItShouldFillInTheNameAndParent() => panel.ShouldSatisfyAllConditions(
            () => panel.ByTestId("edit-category-name").GetAttribute("value").ShouldBe("Water"),
            () => ((IHtmlSelectElement)panel.ByTestId("edit-category-parent")).Value.ShouldBe(home.Id.ToString()));

        void ItShouldOfferTheTopLevelCategoriesButNotItself()
        {
            ((IHtmlSelectElement)panel.ByTestId("edit-category-parent")).Options.Select(o => o.Text)
                .ShouldBe(["No parent (top level)", "Home", "Insurance"]);
            ((IHtmlSelectElement)homePanel.ByTestId("edit-category-parent")).Options.Select(o => o.Text)
                .ShouldBe(["No parent (top level)", "Insurance"]);
        }

        void ItShouldSendTheChangesAndTheRemovalToTheCategory() => panel.ShouldSatisfyAllConditions(
            () => panel.ByTestId("budget-category-edit-form").GetAttribute("hx-put").ShouldBe($"/budgets/{year}/categories/{water.Id}"),
            () => panel.ByTestId("budget-category-remove-form").GetAttribute("hx-delete").ShouldBe($"/budgets/{year}/categories/{water.Id}"),
            () => panel.ByTestId("category-remove").TextContent.Trim().ShouldBe("Remove Water"));
    }

    [Test]
    public async Task AMemberOpensTheMenuOfACategoryThatHasGone()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/{Guid.NewGuid()}/edit");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        ItShouldSaySoAndReloadTheFrame();

        void ItShouldSaySoAndReloadTheFrame() => triggers.RootElement.ShouldSatisfyAllConditions(
            _ => response.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            t => t.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("The budget has no such category."),
            t => t.TryGetProperty("budget-changed", out _).ShouldBeTrue());
    }

    [Test]
    public async Task AMemberRenamesAndMovesACategory()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        CategoryDto water = await AddAsync(client, year, "Water", home.Id);
        CategoryDto utilities = await AddAsync(client, year, "Utilities");

        HttpResponseMessage response = await client.HtmxAsync(
            HttpMethod.Put,
            $"/budgets/{year}/categories/{water.Id}",
            [new("name", " Municipal water "), new("parentId", utilities.Id.ToString())]);
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        ItShouldKeepTheCategoryUnderItsNewNameAndParent();
        ItShouldSayItWasSavedCloseThePanelAndReloadTheFrame();

        void ItShouldKeepTheCategoryUnderItsNewNameAndParent() => stored.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            () => stored.Categories.Single(c => c.Id == home.Id).Children.ShouldBeEmpty(),
            () => stored.Categories.Single(c => c.Id == utilities.Id).Children.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                c => c.Id.ShouldBe(water.Id),
                c => c.Name.ShouldBe("Municipal water")));

        void ItShouldSayItWasSavedCloseThePanelAndReloadTheFrame() => triggers.RootElement.ShouldSatisfyAllConditions(
            t => t.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Saved Municipal water."),
            t => t.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue(),
            t => t.TryGetProperty("budget-changed", out _).ShouldBeTrue());
    }

    [Test]
    public async Task AMemberMovesASubcategoryToTheTopLevel()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        CategoryDto water = await AddAsync(client, year, "Water", home.Id);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Put, $"/budgets/{year}/categories/{water.Id}", [new("name", "Water"), new("parentId", "")]);
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;

        ItShouldMakeItTopLevel();

        void ItShouldMakeItTopLevel() => stored.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            () => stored.Categories.Select(c => c.Name).ShouldBe(["Home", "Water"]));
    }

    [Test]
    [Arguments("   ", "", "edit-category-name", "A category needs a name, of at most 100 characters.")]
    [Arguments("insurance", "", "edit-category-name", "There is already a category called \"insurance\" here.")]
    [Arguments("Home", "not-an-id", "edit-category-parent", "Choose one of the budget's categories, or none.")]
    [Arguments("Home", "insurance", "edit-category-parent", "A category with subcategories can't be moved under another category.")]
    public async Task AMemberChangesACategoryInAWayThatIsRefused(string name, string parent, string field, string message)
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        await AddAsync(client, year, "Water", home.Id);
        CategoryDto insurance = await AddAsync(client, year, "Insurance");
        string parentId = parent == "insurance" ? insurance.Id.ToString() : parent;

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Put, $"/budgets/{year}/categories/{home.Id}", [new("name", name), new("parentId", parentId)]);
        IHtmlDocument document = await response.DocumentAsync();
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;

        ItShouldShowTheFormAgainWithTheReasonByTheField();
        ItShouldKeepWhatWasTyped();
        ItShouldChangeNothing();

        void ItShouldShowTheFormAgainWithTheReasonByTheField() => document.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            () => document.ByTestId("budget-category-edit-form").ShouldNotBeNull(),
            () => document.ByTestId($"error-{field}").TextContent.Trim().ShouldBe(message),
            () => document.ByTestId(field).GetAttribute("aria-invalid").ShouldBe("true"));

        void ItShouldKeepWhatWasTyped() => document.ByTestId("edit-category-name").GetAttribute("value").ShouldBe(name);

        void ItShouldChangeNothing() => stored.Categories.Single(c => c.Id == home.Id).ShouldSatisfyAllConditions(
            c => c.Name.ShouldBe("Home"),
            c => c.ParentId.ShouldBeNull());
    }

    [Test]
    public async Task AMemberRemovesAnEmptyCategory()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        CategoryDto water = await AddAsync(client, year, "Water", home.Id);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/categories/{water.Id}");
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        ItShouldRemoveIt();
        ItShouldSayItWasRemovedCloseThePanelAndReloadTheFrame();

        void ItShouldRemoveIt() => stored.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            () => stored.Categories.ShouldHaveSingleItem().Children.ShouldBeEmpty());

        void ItShouldSayItWasRemovedCloseThePanelAndReloadTheFrame() => triggers.RootElement.ShouldSatisfyAllConditions(
            t => t.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Removed Water."),
            t => t.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue(),
            t => t.TryGetProperty("budget-changed", out _).ShouldBeTrue());
    }

    [Test]
    public async Task AMemberRemovesACategoryThatIsNotEmpty()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        CategoryDto home = await AddAsync(client, year, "Home");
        await AddAsync(client, year, "Water", home.Id);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/categories/{home.Id}");
        IHtmlDocument document = await response.DocumentAsync();
        BudgetDto stored = (await client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{year}", Cancellation))!;

        ItShouldShowTheRemoveFormAgainWithTheReason();
        ItShouldKeepIt();

        void ItShouldShowTheRemoveFormAgainWithTheReason() => document.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            () => document.ByTestId("budget-category-remove-form").GetAttribute("hx-delete").ShouldBe($"/budgets/{year}/categories/{home.Id}"),
            () => document.ByTestId("budget-category-remove-error").TextContent.Trim()
                .ShouldBe("The category isn't empty, so it can't be removed. Remove what is in it first."));

        void ItShouldKeepIt() => stored.Categories.ShouldHaveSingleItem().Children.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AMemberChangesOrRemovesACategoryThatHasGone()
    {
        await using BudgetSession session = await BudgetAsync();
        HttpClient client = session.Client;
        int year = session.Year;
        Guid gone = Guid.NewGuid();

        HttpResponseMessage update = await client.HtmxAsync(HttpMethod.Put, $"/budgets/{year}/categories/{gone}", [new("name", "Home"), new("parentId", "")]);
        HttpResponseMessage remove = await client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/categories/{gone}");
        HttpResponseMessage noBudget = await client.HtmxAsync(HttpMethod.Delete, $"/budgets/{TestYears.Next()}/categories/{gone}");

        ItShouldSaySoCloseThePanelAndReloadTheFrame();

        void ItShouldSaySoCloseThePanelAndReloadTheFrame()
        {
            foreach (HttpResponseMessage response in new[] { update, remove, noBudget })
            {
                using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
                response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
                triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
                triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue();
                triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
            }
        }
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);

        HttpResponseMessage add = await client.HtmxAsync(HttpMethod.Post, "/budgets/2031/categories", [new("name", "Home")]);
        HttpResponseMessage form = await client.HtmxAsync(HttpMethod.Get, "/budgets/2031/categories/new");
        HttpResponseMessage menu = await client.HtmxAsync(HttpMethod.Get, $"/budgets/2031/categories/{Guid.NewGuid()}/edit");
        HttpResponseMessage update = await client.HtmxAsync(HttpMethod.Put, $"/budgets/2031/categories/{Guid.NewGuid()}", [new("name", "Home")]);
        HttpResponseMessage remove = await client.HtmxAsync(HttpMethod.Delete, $"/budgets/2031/categories/{Guid.NewGuid()}");

        ItShouldNotFindAny();

        void ItShouldNotFindAny() => new[] { add, form, menu, update, remove }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }
}
