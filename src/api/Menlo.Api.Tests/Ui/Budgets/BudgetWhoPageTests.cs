using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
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
