using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The budget page's "Who it is for" filter against a real PostgreSQL database: the rail section lists the household,
/// each member and each tag, and the grid shows only the lines for the one the address names.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetWhoPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheSectionListsEveryoneTheHouseholdEachMemberAndEachTag()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={lines.Year}&panel=who&open=all", Cancellation)).DocumentAsync();
        IElement[] choices = [.. document.ByTestId("budget-who").QuerySelectorAll("[data-testid='budget-who-choice']")];

        document.ShouldSatisfyAllConditions(
            () => choices[0].TextContent.ShouldBe("Everyone"),
            () => choices[0].GetAttribute("aria-current").ShouldBe("true"),
            () => choices[1].TextContent.ShouldBe("Household"),
            () => choices[1].GetAttribute("href").ShouldBe($"/budgets?year={lines.Year}&panel=who&who=household&open=all"),
            () => choices.ShouldContain(choice => choice.GetAttribute("href")!.Contains($"who=member%3A{lines.Anna.Id.Value}", StringComparison.Ordinal)),
            () => choices.ShouldContain(choice => choice.TextContent == lines.Tag.Name));
    }

    [Test]
    public async Task AMembersFilterShowsOnlyTheLinesForThem()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={lines.Year}&who=member:{lines.Anna.Id.Value}&open=all", Cancellation)).DocumentAsync();

        document.ShouldSatisfyAllConditions(
            () => LineNames(document).ShouldBe(["Gym"]),
            () => document.ByTestId("budget-who-notice").TextContent.ShouldContain(lines.Anna.DisplayName),
            () => document.ByTestId("budget-who-clear").GetAttribute("href").ShouldBe($"/budgets?year={lines.Year}&open=all"));
    }

    [Test]
    public async Task ATagFilterShowsOnlyTheLinesForTheTag()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={lines.Year}&who=tag:{lines.Tag.Id}&open=all", Cancellation)).DocumentAsync();

        document.ShouldSatisfyAllConditions(
            () => LineNames(document).ShouldBe(["School fees"]),
            () => document.ByTestId("budget-who-notice").TextContent.ShouldContain(lines.Tag.Name));
    }

    [Test]
    public async Task TheHouseholdFilterShowsOnlyTheHouseholdsLines()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={lines.Year}&who=household&open=all", Cancellation)).DocumentAsync();

        LineNames(document).ShouldBe(["Rates"]);
    }

    [Test]
    public async Task TheFilterAppliesInAPersonalView()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={lines.Year}&view={lines.Anna.Id.Value}&who=household&open=all", Cancellation)).DocumentAsync();

        LineNames(document).ShouldBe(["Rates"]);
    }

    [Test]
    public async Task AFilterThatNamesNoOneShowsEveryLine()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument unknown = await (await client.GetAsync($"/budgets?year={lines.Year}&who=nobody&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument badId = await (await client.GetAsync($"/budgets?year={lines.Year}&who=member:nobody&open=all", Cancellation)).DocumentAsync();

        unknown.ShouldSatisfyAllConditions(
            () => LineNames(unknown).Length.ShouldBe(3),
            () => unknown.FindByTestId("budget-who-notice").ShouldBeNull(),
            () => LineNames(badId).Length.ShouldBe(3));
    }

    [Test]
    public async Task AFilterForSomeoneWithNoLinesShowsNone()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={lines.Year}&who=member:{Guid.NewGuid()}&open=all", Cancellation)).DocumentAsync();

        document.ShouldSatisfyAllConditions(
            () => LineNames(document).ShouldBeEmpty(),
            () => document.ByTestId("budget-who-notice").TextContent.ShouldContain("no longer listed"));
    }

    [Test]
    public async Task OnlyTagsHaveARenameButton()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={lines.Year}&panel=who", Cancellation)).DocumentAsync();
        IElement[] rows = [.. page.ByTestId("budget-who").QuerySelectorAll("li")];

        rows.Where(row => row.FindByTestId("budget-tag-edit") is null).ShouldAllBe(
            row => !row.ByTestId("budget-who-choice").GetAttribute("href")!.Contains("who=tag", StringComparison.Ordinal));
        rows.Where(row => row.FindByTestId("budget-tag-edit") is not null).ShouldAllBe(
            row => row.ByTestId("budget-who-choice").GetAttribute("href")!.Contains("who=tag", StringComparison.Ordinal));
        EditOf(page, lines.Tag).GetAttribute("aria-label").ShouldBe($"Rename {lines.Tag.Name}");
    }

    [Test]
    public async Task ARenameShowsInEveryYearAndKeepsTheFilterAndTheLines()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);
        int other = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(other), Cancellation)).EnsureSuccessStatusCode();
        string url = $"/budgets?year={lines.Year}&panel=who&who=tag:{lines.Tag.Id}&open=all";
        string name = $"Child B {Guid.NewGuid():N}";
        string plan = await client.GetStringAsync($"/api/budgets/{lines.Year}/plan", Cancellation);

        IHtmlDocument form = await EditFormAsync(client, await (await client.GetAsync(url, Cancellation)).DocumentAsync(), lines.Tag);
        HttpResponseMessage response = await SaveAsync(client, form, $" {name} ");
        IHtmlDocument page = await (await client.GetAsync(url, Cancellation)).DocumentAsync();
        IHtmlDocument otherPage = await (await client.GetAsync($"/budgets?year={other}&panel=who", Cancellation)).DocumentAsync();

        form.ByTestId("budget-tag-edit-form").TextContent.ShouldContain("This changes the name in every year's budget.");
        ItShouldSaySo();
        ItShouldShowTheNewNameUnderTheSameFilter();
        otherPage.ByTestId("budget-who").TextContent.ShouldContain(name);
        (await client.GetStringAsync($"/api/budgets/{lines.Year}/plan", Cancellation)).ShouldBe(plan);

        void ItShouldSaySo()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            response.Triggers().ShouldContain($"Saved {name}.");
            response.Triggers().ShouldContain("budget-changed");
        }

        void ItShouldShowTheNewNameUnderTheSameFilter() => page.ShouldSatisfyAllConditions(
            () => LineNames(page).ShouldBe(["School fees"]),
            () => page.ByTestId("budget-who-notice").TextContent.ShouldContain(name),
            () => page.ByTestId("budget-who").QuerySelector("[aria-current='true']")!.TextContent.ShouldBe(name));
    }

    [Test]
    public async Task CancellingBringsBackTheRowWithItsLinkAndThePagesState()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);
        IHtmlDocument page = await (await client.GetAsync(
            $"/budgets?year={lines.Year}&panel=who&view={lines.Anna.Id.Value}&who=household&open=all", Cancellation)).DocumentAsync();

        IHtmlDocument form = await EditFormAsync(client, page, lines.Tag);
        IHtmlDocument row = await (await client.HtmxAsync(
            HttpMethod.Get, form.ByTestId("budget-tag-edit-cancel").GetAttribute("hx-get")!)).DocumentAsync();

        row.QuerySelector("li")!.OuterHtml.ShouldBe(EditOf(page, lines.Tag).Closest("li")!.OuterHtml);
    }

    [Test]
    public async Task AnotherTagsNameIsRefusedButTheTagsOwnInAnotherCaseIsSaved()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);
        string taken = $"Child C {Guid.NewGuid():N}";
        (await client.PostAsJsonAsync("/api/beneficiary-tags", new BeneficiaryTagRequest(taken), Cancellation)).EnsureSuccessStatusCode();
        IHtmlDocument form = await EditFormAsync(
            client, await (await client.GetAsync($"/budgets?year={lines.Year}&panel=who", Cancellation)).DocumentAsync(), lines.Tag);

        HttpResponseMessage refused = await SaveAsync(client, form, taken.ToUpperInvariant());
        HttpResponseMessage own = await SaveAsync(client, form, lines.Tag.Name.ToUpperInvariant());

        await ItShouldBeRefusedAsync(refused, lines, taken.ToUpperInvariant(), "There is already a beneficiary tag called");
        own.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        own.Triggers().ShouldContain($"Saved {lines.Tag.Name.ToUpperInvariant()}.");
    }

    [Test]
    [Arguments(0)]
    [Arguments(101)]
    public async Task ABlankOrLongNameIsRefusedAndKeepsWhatWasTyped(int length)
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);
        IHtmlDocument form = await EditFormAsync(
            client, await (await client.GetAsync($"/budgets?year={lines.Year}&panel=who", Cancellation)).DocumentAsync(), lines.Tag);
        string name = new('a', length);

        await ItShouldBeRefusedAsync(await SaveAsync(client, form, name), lines, name, "A beneficiary tag needs a name");
    }

    [Test]
    public async Task ARenameIsSavedWhileAProposalIsWorkedOnAndTheProposalStays()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Lines lines = await SetUpLinesAsync(factory, client);
        HttpResponseMessage created = await client.PostAsJsonAsync(
            $"/api/budgets/{lines.Year}/proposals", new CreateProposalRequest("Move in June"), Cancellation);
        ProposalDto proposal = (await created.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.HtmxAsync(HttpMethod.Post, $"/budgets/{lines.Year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();
        string proposals = await client.GetStringAsync($"/api/budgets/{lines.Year}/proposals", Cancellation);
        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={lines.Year}&panel=who", Cancellation)).DocumentAsync();
        string name = $"Child B {Guid.NewGuid():N}";

        HttpResponseMessage response = await SaveAsync(client, await EditFormAsync(client, page, lines.Tag), name);

        response.Triggers().ShouldContain($"Saved {name}.");
        (await client.GetStringAsync($"/api/beneficiary-tags/{lines.Tag.Id}", Cancellation)).ShouldContain(name);
        (await client.GetStringAsync($"/api/budgets/{lines.Year}/proposals", Cancellation)).ShouldBe(proposals);
    }

    [Test]
    public async Task ATagThatHasGoneGetsAnErrorToastAndAReload()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string url = $"/budgets/beneficiary-tags/{Guid.NewGuid()}";

        foreach (HttpResponseMessage response in new[]
        {
            await client.HtmxAsync(HttpMethod.Get, url),
            await client.HtmxAsync(HttpMethod.Get, $"{url}/edit"),
            await client.HtmxAsync(HttpMethod.Put, url, [new("name", "Child B")])
        })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            response.Triggers().ShouldContain("There is no such beneficiary tag.");
            response.Triggers().ShouldContain("budget-changed");
        }
    }

    // The rename button of a tag's row
    private static IElement EditOf(IHtmlDocument page, BeneficiaryTagDto tag) =>
        page.ByTestId("budget-who").QuerySelectorAll("[data-testid='budget-tag-edit']")
            .Single(button => button.GetAttribute("hx-get")!.Contains($"/{tag.Id}/", StringComparison.Ordinal));

    private static async Task<IHtmlDocument> EditFormAsync(HttpClient client, IHtmlDocument page, BeneficiaryTagDto tag) =>
        await (await client.HtmxAsync(HttpMethod.Get, EditOf(page, tag).GetAttribute("hx-get")!)).DocumentAsync();

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, IHtmlDocument form, string name) =>
        client.HtmxAsync(HttpMethod.Put, form.ByTestId("budget-tag-edit-form").GetAttribute("hx-put")!, [new("name", name)]);

    private static async Task ItShouldBeRefusedAsync(HttpResponseMessage response, Lines lines, string typed, string reason)
    {
        IHtmlDocument form = await response.DocumentAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        ((IHtmlInputElement)form.ByTestId("budget-tag-edit-name")).Value.ShouldBe(typed);
        form.ByTestId($"error-tag-name-{lines.Tag.Id}").TextContent.ShouldContain(reason);
        form.ByTestId("budget-tag-edit-cancel").GetAttribute("hx-get")!.ShouldContain("panel=who");
    }

    private static string[] LineNames(IHtmlDocument document) =>
        [.. document.QuerySelectorAll("[data-testid='budget-line-row']").Select(row => row.ByTestId("budget-line-name").TextContent.Trim())];

    private sealed record Lines(int Year, User Anna, BeneficiaryTagDto Tag);

    // A year with three lines: Rates for the household, Gym for Anna and School fees for the tag "Child A"
    private async Task<Lines> SetUpLinesAsync(PostgresTestWebApplicationFactory factory, HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User anna = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"Anna {Guid.NewGuid():N}");
        HttpResponseMessage tagResponse = await client.PostAsJsonAsync("/api/beneficiary-tags", new BeneficiaryTagRequest($"Child A {Guid.NewGuid():N}"), Cancellation);
        BeneficiaryTagDto tag = (await tagResponse.Content.ReadFromJsonAsync<BeneficiaryTagDto>(Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        CategoryDto home = (await category.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();

        async Task AddAsync(string name, BeneficiaryDto beneficiary) =>
            (await client.PostAsJsonAsync($"/api/budgets/{year}/lines", new AddLineRequest(
                home.Id,
                name,
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(anna.Id.Value, 100)],
                beneficiary), Cancellation)).EnsureSuccessStatusCode();

        await AddAsync("Rates", new BeneficiaryDto(Household: true));
        await AddAsync("Gym", new BeneficiaryDto(MemberId: anna.Id.Value));
        await AddAsync("School fees", new BeneficiaryDto(TagId: tag.Id));

        return new Lines(year, anna, tag);
    }
}
