using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The budget page's view picker against a real PostgreSQL database: the whole plan, the household and each member,
/// each view with its net, and the grid and month strip re-rendered for the view the address names.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetViewPickerPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ThePickerListsTheWholePlanTheHouseholdAndEachMemberWithTheirNet()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, User anna, User ben) = await SetUpSharedRatesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();
        IElement[] choices = [.. document.ByTestId("budget-view-picker").QuerySelectorAll("[data-testid='budget-view-choice']")];

        ItShouldStartWithTheWholePlanSelected();
        ItShouldShowTheHouseholdsNetForTheYear();
        ItShouldShowEachMembersShareOfTheYear();
        ItShouldLinkEachChoiceToItsView();

        void ItShouldStartWithTheWholePlanSelected() => document.ShouldSatisfyAllConditions(
            () => Name(choices[0]).ShouldBe("Whole plan"),
            () => choices[0].GetAttribute("aria-current").ShouldBe("true"),
            () => choices.Count(choice => choice.GetAttribute("aria-current") == "true").ShouldBe(1),
            () => Net(choices[0]).ShouldContain(MoneyFormat.Rand(-48_000m)),
            () => document.ByTestId("budget-eyebrow").TextContent.Trim().ShouldBe("Whole plan view"));

        void ItShouldShowTheHouseholdsNetForTheYear() => document.ShouldSatisfyAllConditions(
            () => Name(choices[1]).ShouldBe("Household"),
            () => Net(choices[1]).ShouldContain(MoneyFormat.Rand(-48_000m)));

        void ItShouldShowEachMembersShareOfTheYear() => document.ShouldSatisfyAllConditions(
            () => Net(MemberChoice(choices, anna)).ShouldContain(MoneyFormat.Rand(-24_000m)),
            () => Net(MemberChoice(choices, ben)).ShouldContain(MoneyFormat.Rand(-24_000m)));

        void ItShouldLinkEachChoiceToItsView() => document.ShouldSatisfyAllConditions(
            () => choices[1].GetAttribute("href").ShouldBe($"/budgets?year={year}&view=household&open=all"),
            () => MemberChoice(choices, anna).GetAttribute("href").ShouldBe($"/budgets?year={year}&view={anna.Id.Value}&open=all"),
            () => choices[0].GetAttribute("href").ShouldBe($"/budgets?year={year}&open=all"));
    }

    [Test]
    public async Task AMembersViewShowsTheirShareInTheGridAndTheMonthStrip()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, User anna, _) = await SetUpSharedRatesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={year}&view={anna.Id.Value}&open=all", Cancellation)).DocumentAsync();

        ItShouldSelectOnlyThatMember();
        ItShouldShowHalfOfTheLineInEachMonth();
        ItShouldNotOfferTheWholePlansForm();
        ItShouldShowTheMembersNetInTheMonthStrip();

        void ItShouldSelectOnlyThatMember()
        {
            IElement[] selected = [.. document.QuerySelectorAll("[data-testid='budget-view-choice'][aria-current='true']")];
            selected.Length.ShouldBe(1);
            Name(selected[0]).ShouldBe(Name(MemberChoice([.. document.QuerySelectorAll("[data-testid='budget-view-choice']")], anna)));
        }

        void ItShouldShowHalfOfTheLineInEachMonth()
        {
            IElement row = document.QuerySelectorAll("[data-testid='budget-line-row']").Single();
            IElement[] amounts = [.. row.QuerySelectorAll("[data-testid='budget-line-amount']")];
            amounts.Length.ShouldBe(12);
            amounts[0].PlannedText().ShouldStartWith(MoneyFormat.Rand(2_000m));
            row.ByTestId("budget-line-total").TextContent.Trim().ShouldBe(MoneyFormat.Rand(24_000m));
        }

        void ItShouldNotOfferTheWholePlansForm() =>
            document.QuerySelector("[data-testid='budget-category-edit']").ShouldBeNull();

        void ItShouldShowTheMembersNetInTheMonthStrip() =>
            document.QuerySelectorAll("[data-testid='budget-month']").First().ByTestId("budget-net").TextContent.ShouldContain(MoneyFormat.Rand(-2_000m));
    }

    [Test]
    public async Task TheHouseholdViewShowsTheWholeLine()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, _, _) = await SetUpSharedRatesAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={year}&view=household&open=all", Cancellation)).DocumentAsync();

        IElement row = document.QuerySelectorAll("[data-testid='budget-line-row']").Single();
        document.ShouldSatisfyAllConditions(
            () => document.QuerySelector("[data-testid='budget-view-choice'][aria-current='true']")!.ByTestId("budget-view-name").TextContent.ShouldBe("Household"),
            () => row.QuerySelectorAll("[data-testid='budget-line-amount']")[0].PlannedText().ShouldStartWith(MoneyFormat.Rand(4_000m)),
            () => document.ByTestId("budget-month-year").ByTestId("budget-net").TextContent.ShouldContain(MoneyFormat.Rand(-48_000m)));
    }

    [Test]
    public async Task AViewThatIsNotOneShowsTheWholePlan()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (int year, _, _) = await SetUpSharedRatesAsync(factory, client);

        IHtmlDocument unknown = await (await client.GetAsync($"/budgets?year={year}&view=nobody&open=all", Cancellation)).DocumentAsync();
        HttpResponseMessage stranger = await client.GetAsync($"/budgets?year={year}&view={Guid.NewGuid()}&open=all", Cancellation);
        IHtmlDocument strangerPage = await stranger.DocumentAsync();

        unknown.QuerySelector("[data-testid='budget-view-choice'][aria-current='true']")!.ByTestId("budget-view-name").TextContent.ShouldBe("Whole plan");
        strangerPage.QuerySelector("[data-testid='budget-category-edit']").ShouldNotBeNull();
    }

    [Test]
    public async Task AYearWithoutABudgetHasNoPicker()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={TestYears.Next()}&open=all", Cancellation)).DocumentAsync();

        document.FindByTestId("budget-view-picker").ShouldBeNull();
    }

    private static string Name(IElement choice) => choice.ByTestId("budget-view-name").TextContent.Trim();

    private static string Net(IElement choice) => choice.ByTestId("budget-view-net").TextContent;

    private static IElement MemberChoice(IElement[] choices, User member) =>
        choices.Single(choice => choice.GetAttribute("href")!.Contains($"view={member.Id.Value}", StringComparison.Ordinal));

    // A year whose one line, Rates at R4 000 a month, is shared by two members, from January
    private async Task<(int Year, User Anna, User Ben)> SetUpSharedRatesAsync(PostgresTestWebApplicationFactory factory, HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User anna = await NewMemberAsync(factory, "Anna");
        User ben = await NewMemberAsync(factory, "Ben");
        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        CategoryDto home = (await category.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage line = await client.PostAsJsonAsync($"/api/budgets/{year}/lines", new AddLineRequest(
            home.Id,
            "Rates",
            LineDirection.Expense,
            LineType.Fixed,
            [new PayerDto(anna.Id.Value, 50), new PayerDto(ben.Id.Value, 50)],
            new BeneficiaryDto(Household: true)), Cancellation);
        LineDto rates = (await line.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits", new CommitRequest(1, [new LineAmountDto(rates.Id, 4_000)]), Cancellation)).EnsureSuccessStatusCode();

        return (year, anna, ben);
    }

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory, string name) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"{name} {Guid.NewGuid():N}");
}
