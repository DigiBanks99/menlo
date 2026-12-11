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
/// The line panel a category's form opens: adding a line, changing or moving one, and removing one, against a real
/// PostgreSQL database. The current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetLinePanelPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheCategorysFormOffersToAddAndChangeLines()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;

        IHtmlDocument page = await (await household.Client.GetAsync($"/budgets?year={year}&edit={household.Water}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument empty = await (await household.Client.GetAsync($"/budgets?year={year}&edit={household.Garden}&open=all", Cancellation)).DocumentAsync();
        IElement form = page.ByTestId("budget-plan-form");

        ItShouldOfferToAddALine();
        ItShouldOfferToChangeEachLine();
        ItShouldOfferToAddALineToAnEmptyCategory();

        void ItShouldOfferToAddALine() => form.ByTestId("plan-add-line").ShouldSatisfyAllConditions(
            b => b.TextContent.Trim().ShouldBe("Add a line to Water"),
            b => b.GetAttribute("type").ShouldBe("button"),
            b => b.GetAttribute("hx-get").ShouldBe($"/budgets/{year}/categories/{household.Water}/lines/new"),
            b => b.GetAttribute("hx-target").ShouldBe("#mnl-panel-host"));

        void ItShouldOfferToChangeEachLine()
        {
            IElement[] buttons = [.. form.QuerySelectorAll("[data-testid='plan-line-edit']")];
            buttons.Select(b => b.GetAttribute("aria-label")).ShouldBe(["Change or remove Municipal water", "Change or remove Sewerage"]);
            buttons[0].GetAttribute("hx-get").ShouldBe($"/budgets/{year}/lines/{household.Municipal}/edit");
        }

        void ItShouldOfferToAddALineToAnEmptyCategory()
        {
            IElement emptyForm = empty.ByTestId("budget-plan-form");
            emptyForm.ByTestId("budget-plan-form-message").TextContent.Trim().ShouldBe("Garden has no lines yet. Add one, then set its amount here.");
            emptyForm.ByTestId("plan-add-line").GetAttribute("hx-get").ShouldBe($"/budgets/{year}/categories/{household.Garden}/lines/new");
        }
    }

    [Test]
    public async Task AMemberOpensThePanelToAddALine()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;

        HttpResponseMessage response = await household.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/{household.Water}/lines/new");
        IHtmlDocument panel = await response.DocumentAsync();
        IElement form = panel.ByTestId("budget-line-form");
        Guid me = await household.MemberIdAsync("Test User");

        ItShouldOpenThePanelForTheCategory();
        ItShouldPostANewExpenseInTheCategory();
        ItShouldStartWithTheMemberSignedInPayingAll();
        ItShouldOfferMembersTagsAndANewTag();

        void ItShouldOpenThePanelForTheCategory()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            panel.ByTestId("budget-line-panel-title").TextContent.Trim().ShouldBe("Add a line to Water");
            panel.FindByTestId("budget-line-remove-form").ShouldBeNull();
        }

        void ItShouldPostANewExpenseInTheCategory() => form.ShouldSatisfyAllConditions(
            f => f.GetAttribute("hx-post").ShouldBe($"/budgets/{year}/lines"),
            f => f.QuerySelector("input[name='categoryId']")!.GetAttribute("value").ShouldBe(household.Water.ToString()),
            f => ((IHtmlSelectElement)f.ByTestId("line-direction")).Value.ShouldBe("expense"),
            f => ((IHtmlSelectElement)f.ByTestId("line-type")).Value.ShouldBe("fixed"),
            f => ((IHtmlInputElement)f.ByTestId("line-can-be-cut")).IsChecked.ShouldBeFalse(),
            f => f.ByTestId("line-save").TextContent.Trim().ShouldBe("Add line"));

        void ItShouldStartWithTheMemberSignedInPayingAll()
        {
            IElement row = form.ByTestId("line-payers").QuerySelector("[data-mnl-rows-list] [data-testid='line-payer-row']")!;
            ((IHtmlSelectElement)row.ByTestId("line-payer")).Value.ShouldBe(me.ToString());
            ((IHtmlInputElement)row.ByTestId("line-payer-percent")).Value.ShouldBe("100");
            form.ByTestId("line-payers-total").ShouldSatisfyAllConditions(
                t => t.TextContent.ShouldBe("100%"),
                t => t.GetAttribute("data-on-target").ShouldBe("true"));
        }

        void ItShouldOfferMembersTagsAndANewTag()
        {
            string[] options = [.. form.ByTestId("line-beneficiary").QuerySelectorAll("option").Select(o => o.TextContent.Trim())];
            options[0].ShouldBe("The household");
            options.ShouldContain("Line Panel Member");
            options[^1].ShouldBe("Someone else: a new tag");
            ((IHtmlSelectElement)form.ByTestId("line-beneficiary")).Value.ShouldBe("household");
        }
    }

    [Test]
    public async Task AMemberAddsALineForANewTag()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        string tag = $"Child {Guid.NewGuid():N}"[..14];

        HttpResponseMessage added = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/lines",
            [
                new("categoryId", household.Water.ToString()), new("name", "Garden tap"), new("direction", "expense"),
                new("lineType", "variable"), new("payerId", household.Member.Id.Value.ToString()), new("payerPercent", "60"),
                new("payerId", (await household.MemberIdAsync("Test User")).ToString()), new("payerPercent", "40"),
                new("beneficiary", "new"), new("newTag", tag), new("canBeCut", "true")
            ]);
        HttpResponseMessage again = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/lines",
            [
                new("categoryId", household.Water.ToString()), new("name", "Pool"), new("direction", "expense"),
                new("lineType", "fixed"), new("payerId", household.Member.Id.Value.ToString()), new("payerPercent", "100"),
                new("beneficiary", "new"), new("newTag", tag.ToUpperInvariant())
            ]);
        using JsonDocument triggers = JsonDocument.Parse(added.Triggers());
        List<BeneficiaryTagDto> tags = (await household.Client.GetFromJsonAsync<List<BeneficiaryTagDto>>("/api/beneficiary-tags", Cancellation))!;
        PlanDto plan = (await household.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;
        PlanLineDto line = plan.Categories.Single(c => c.Id == household.Water).Lines.Single(l => l.Name == "Garden tap");

        ItShouldSayItWasAddedCloseThePanelAndReloadTheFrame();
        ItShouldAddTheLineToTheCategory();
        ItShouldMakeTheTagOnceAndReuseIt();

        void ItShouldSayItWasAddedCloseThePanelAndReloadTheFrame() => added.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            _ => triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Added Garden tap."),
            x => triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue(),
            x => triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue());

        void ItShouldAddTheLineToTheCategory() => line.Direction.ShouldBe(LineDirection.Expense);

        void ItShouldMakeTheTagOnceAndReuseIt()
        {
            again.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            tags.Count(t => string.Equals(t.Name, tag, StringComparison.OrdinalIgnoreCase)).ShouldBe(1);
        }
    }

    [Test]
    [Arguments("add")]
    [Arguments("edit")]
    public async Task ARefusedLineLeavesNoNewTag(string how)
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        string tag = $"Child {Guid.NewGuid():N}"[..14];
        // A payer who isn't a member is refused
        KeyValuePair<string, string>[] fields =
        [
            new("categoryId", household.Water.ToString()), new("name", "Garden tap"), new("direction", "expense"),
            new("lineType", "fixed"), new("payerId", Guid.NewGuid().ToString()), new("payerPercent", "100"),
            new("beneficiary", "new"), new("newTag", tag)
        ];

        HttpResponseMessage response = await household.Client.HtmxAsync(
            how == "add" ? HttpMethod.Post : HttpMethod.Put,
            how == "add" ? $"/budgets/{year}/lines" : $"/budgets/{year}/lines/{household.Municipal}",
            fields);
        List<BeneficiaryTagDto> after = (await household.Client.GetFromJsonAsync<List<BeneficiaryTagDto>>("/api/beneficiary-tags", Cancellation))!;

        ItShouldRefuseTheLine();
        ItShouldLeaveTheTagListAsItWas();

        void ItShouldRefuseTheLine() => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // The tag list is shared with the other tests, so look for this test's tag
        void ItShouldLeaveTheTagListAsItWas() => after.ShouldNotContain(t => string.Equals(t.Name, tag, StringComparison.OrdinalIgnoreCase));
    }

    [Test]
    [Arguments("name", "", "Give the line a name.")]
    [Arguments("payerPercent", "60", "The shares add to 60%. They must add to 100%.")]
    [Arguments("payerId", "", "Choose who pays on every row.")]
    [Arguments("beneficiary", "new", "Type the name of the new tag, such as Child A.")]
    [Arguments("lineType", "sometimes", "Choose the line's type.")]
    [Arguments("direction", "", "Choose whether the line is an expense or income.")]
    public async Task AMemberAddsALineThatIsWrong(string field, string value, string message)
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        Dictionary<string, string> fields = new()
        {
            ["categoryId"] = household.Water.ToString(),
            ["name"] = "Garden tap",
            ["direction"] = "expense",
            ["lineType"] = "fixed",
            ["payerId"] = household.Member.Id.Value.ToString(),
            ["payerPercent"] = "100",
            ["beneficiary"] = "household",
            [field] = value
        };

        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{year}/lines", [.. fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value))]);
        IHtmlDocument document = await response.DocumentAsync();
        IElement form = document.ByTestId("budget-line-form");
        PlanDto plan = (await household.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;

        ItShouldShowTheFormAgainWithTheProblem();
        ItShouldKeepWhatWasTyped();
        ItShouldAddNothing();

        void ItShouldShowTheFormAgainWithTheProblem()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            form.TextContent.ShouldContain(message);
            form.QuerySelectorAll("[aria-invalid='true']").Length.ShouldBeGreaterThan(0);
        }

        void ItShouldKeepWhatWasTyped() => ((IHtmlInputElement)form.ByTestId("line-name")).Value.ShouldBe(fields["name"]);

        void ItShouldAddNothing() => plan.Categories.Single(c => c.Id == household.Water).Lines.Count.ShouldBe(2);
    }

    [Test]
    public async Task AMemberAddsALineForSomeoneWhoHasNeverSignedIn()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;

        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/lines",
            [
                new("categoryId", household.Water.ToString()), new("name", "Garden tap"), new("direction", "expense"),
                new("lineType", "fixed"), new("payerId", Guid.NewGuid().ToString()), new("payerPercent", "100"),
                new("beneficiary", "household")
            ]);
        IElement form = (await response.DocumentAsync()).ByTestId("budget-line-form");

        ItShouldRefuseThePayer();

        void ItShouldRefuseThePayer()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            form.ByTestId("line-payer").GetAttribute("aria-invalid").ShouldBe("true");
        }
    }

    [Test]
    public async Task AMemberChangesAndMovesALine()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        await household.CommitAsync(7, (household.Municipal, 2200m));

        IHtmlDocument panel = await (await household.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/lines/{household.Municipal}/edit")).DocumentAsync();
        IElement form = panel.ByTestId("budget-line-form");
        HttpResponseMessage saved = await household.Client.HtmxAsync(
            HttpMethod.Put,
            $"/budgets/{year}/lines/{household.Municipal}",
            [
                new("categoryId", household.Garden.ToString()), new("name", "Borehole"), new("lineType", "variable"),
                new("payerId", household.Member.Id.Value.ToString()), new("payerPercent", "100"),
                new("beneficiary", $"member:{household.Member.Id.Value}"), new("canBeCut", "true")
            ]);
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());
        PlanDto plan = (await household.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;

        ItShouldShowTheLineAsItIs();
        ItShouldSayItWasSaved();
        ItShouldMoveTheLineWithItsAmounts();

        void ItShouldShowTheLineAsItIs()
        {
            panel.ByTestId("budget-line-panel-title").TextContent.Trim().ShouldBe("Municipal water");
            form.GetAttribute("hx-put").ShouldBe($"/budgets/{year}/lines/{household.Municipal}");
            ((IHtmlInputElement)form.ByTestId("line-name")).Value.ShouldBe("Municipal water");
            ((IHtmlSelectElement)form.ByTestId("line-category")).Value.ShouldBe(household.Water.ToString());
            form.ByTestId("line-category").QuerySelectorAll("option").Select(o => o.TextContent.Trim())
                .ShouldBe(["Home › Garden", "Home › Water", "Insurance", "Salary"]);
            form.FindByTestId("line-direction").ShouldBeNull();
            form.ByTestId("line-direction-text").TextContent.Trim().ShouldBe("Expense");
            form.ByTestId("line-save").TextContent.Trim().ShouldBe("Save");
            panel.ByTestId("line-remove").TextContent.Trim().ShouldBe("Remove Municipal water");
        }

        void ItShouldSayItWasSaved() => saved.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            _ => triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Saved Borehole."),
            x => triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue());

        void ItShouldMoveTheLineWithItsAmounts()
        {
            plan.Categories.Single(c => c.Id == household.Water).Lines.Select(l => l.Name).ShouldBe(["Sewerage"]);
            PlanLineDto moved = plan.Categories.Single(c => c.Id == household.Garden).Lines.ShouldHaveSingleItem();
            moved.Name.ShouldBe("Borehole");
            moved.Months[6].ShouldBe(2200m);
        }
    }

    [Test]
    public async Task AMemberChangesALineThatIsWrongOrGone()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        Guid gone = Guid.NewGuid();

        HttpResponseMessage wrong = await household.Client.HtmxAsync(
            HttpMethod.Put,
            $"/budgets/{year}/lines/{household.Municipal}",
            [
                new("categoryId", household.Home.ToString()), new("name", "Municipal water"), new("lineType", "fixed"),
                new("payerId", household.Member.Id.Value.ToString()), new("payerPercent", "100"), new("beneficiary", "household")
            ]);
        IElement form = (await wrong.DocumentAsync()).ByTestId("budget-line-form");
        HttpResponseMessage panel = await household.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/lines/{gone}/edit");
        HttpResponseMessage save = await household.Client.HtmxAsync(
            HttpMethod.Put, $"/budgets/{year}/lines/{gone}", [new("name", "Anything")]);
        HttpResponseMessage remove = await household.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/lines/{gone}");

        ItShouldRefuseACategoryWithSubcategories();
        ItShouldSayALineThatHasGoneHasGone();

        void ItShouldRefuseACategoryWithSubcategories()
        {
            wrong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            form.ByTestId("line-category").GetAttribute("aria-invalid").ShouldBe("true");
        }

        void ItShouldSayALineThatHasGoneHasGone()
        {
            foreach (HttpResponseMessage response in new[] { panel, save, remove })
            {
                response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
                using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
                triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
                triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
            }
        }
    }

    [Test]
    public async Task AMemberRemovesALine()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;

        HttpResponseMessage removed = await household.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/lines/{household.Sewerage}");
        using JsonDocument triggers = JsonDocument.Parse(removed.Triggers());
        PlanDto plan = (await household.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;

        ItShouldSayItWasRemovedAndReloadTheFrame();
        ItShouldRemoveTheLine();

        void ItShouldSayItWasRemovedAndReloadTheFrame() => removed.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NoContent),
            _ => triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Removed Sewerage."),
            x => triggers.RootElement.TryGetProperty("mnl:close-panel", out _).ShouldBeTrue(),
            x => triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue());

        void ItShouldRemoveTheLine() =>
            plan.Categories.Single(c => c.Id == household.Water).Lines.Select(l => l.Name).ShouldBe(["Municipal water"]);
    }

    [Test]
    public async Task AMemberRemovesALineWithAnAmountPlannedInAFrozenMonth()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        await using (PostgresTestWebApplicationFactory january = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero)))
        {
            using HttpClient early = await january.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
            (await early.PostAsJsonAsync(
                $"/api/budgets/{year}/commits",
                new CommitRequest(1, [new LineAmountDto(household.Sewerage, 300m)]),
                Cancellation)).EnsureSuccessStatusCode();
        }

        HttpResponseMessage response = await household.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{year}/lines/{household.Sewerage}");
        IElement form = (await response.DocumentAsync()).ByTestId("budget-line-remove-form");
        PlanDto plan = (await household.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;

        ItShouldShowTheRefusalOnTheRemoveForm();
        ItShouldKeepTheLine();

        void ItShouldShowTheRefusalOnTheRemoveForm()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            form.ByTestId("budget-line-remove-error").TextContent.Trim().ShouldNotBeNullOrWhiteSpace();
            form.GetAttribute("hx-delete").ShouldBe($"/budgets/{year}/lines/{household.Sewerage}");
        }

        void ItShouldKeepTheLine() =>
            plan.Categories.Single(c => c.Id == household.Water).Lines.Select(l => l.Name).ShouldContain("Sewerage");
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        Guid id = Guid.NewGuid();

        HttpResponseMessage[] responses =
        [
            await client.HtmxAsync(HttpMethod.Get, $"/budgets/2026/categories/{id}/lines/new"),
            await client.HtmxAsync(HttpMethod.Post, $"/budgets/2026/lines", [new("name", "x")]),
            await client.HtmxAsync(HttpMethod.Get, $"/budgets/2026/lines/{id}/edit"),
            await client.HtmxAsync(HttpMethod.Put, $"/budgets/2026/lines/{id}", [new("name", "x")]),
            await client.HtmxAsync(HttpMethod.Delete, $"/budgets/2026/lines/{id}")
        ];

        ItShouldFindNone();

        void ItShouldFindNone() => responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    // A budget with Home > Water (two lines) and Home > Garden (none), Insurance and Salary, on 15 July
    private async Task<Household> HouseholdAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Line Panel Member");

        Household household = new(factory, client, year, member);
        CategoryDto home = await household.AddCategoryAsync("Home");
        household.Home = home.Id;
        household.Water = (await household.AddCategoryAsync("Water", home.Id)).Id;
        household.Garden = (await household.AddCategoryAsync("Garden", home.Id)).Id;
        await household.AddCategoryAsync("Insurance");
        await household.AddCategoryAsync("Salary");
        household.Municipal = await household.AddLineAsync(household.Water, "Municipal water");
        household.Sewerage = await household.AddLineAsync(household.Water, "Sewerage");
        return household;
    }

    // An app with the budget on and a budget for the year, a client signed in to it, and the household's categories
    private sealed class Household(PostgresTestWebApplicationFactory factory, HttpClient client, int year, User member) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public User Member => member;

        public Guid Home { get; set; }

        public Guid Water { get; set; }

        public Guid Garden { get; set; }

        public Guid Municipal { get; set; }

        public Guid Sewerage { get; set; }

        public async Task<CategoryDto> AddCategoryAsync(string name, Guid? parentId = null)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name, parentId), Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
        }

        public async Task<Guid> AddLineAsync(Guid categoryId, string name)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(categoryId, name, LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        }

        public async Task<Guid> MemberIdAsync(string displayName) =>
            (await client.GetFromJsonAsync<List<MemberDto>>("/api/members", Cancellation))!.First(m => m.DisplayName == displayName).Id;

        public async Task CommitAsync(int fromMonth, params (Guid LineId, decimal Amount)[] amounts) =>
            (await client.PostAsJsonAsync(
                $"/api/budgets/{year}/commits",
                new CommitRequest(fromMonth, [.. amounts.Select(a => new LineAmountDto(a.LineId, a.Amount))]),
                Cancellation)).EnsureSuccessStatusCode();

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
