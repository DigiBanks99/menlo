using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The budget page's view picker with rental units against a real PostgreSQL database: each unit is listed with its
/// rental profit, and choosing one re-renders the grid and the month strip for its view.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetRentalViewPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ThePickerListsEachRentalUnitAfterTheMembersWithItsRentalProfitForTheYear()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] choices = [.. document.ByTestId("budget-view-picker").QuerySelectorAll("[data-testid='budget-view-choice']")];
        IElement unit = choices.Single(choice => Name(choice) == setup.Unit.Name);

        ItShouldListUnitsAfterEveryMember();
        ItShouldShowTheUnitsRentalProfitForTheYear();
        ItShouldLinkToTheUnitsView();
        ItShouldLeaveTheWholePlanSelected();

        void ItShouldListUnitsAfterEveryMember()
        {
            // Other tests' units share the database, so only the order is asserted
            bool[] isUnit = [.. choices.Select(choice => choice.GetAttribute("href")!.Contains("view=rental:", StringComparison.Ordinal))];
            isUnit.SkipWhile(flag => !flag).ShouldAllBe(flag => flag);
            isUnit.ShouldContain(true);
        }

        void ItShouldShowTheUnitsRentalProfitForTheYear() =>
            // May's R1 500, then R600 in each month from June, when the 30% share starts
            Net(unit).ShouldContain(MoneyFormat.Number(1_500m + (7 * 600m)));

        void ItShouldLinkToTheUnitsView() =>
            unit.GetAttribute("href").ShouldBe($"/budgets?year={setup.Year}&view=rental:{setup.Unit.Id}&open=all");

        void ItShouldLeaveTheWholePlanSelected() =>
            choices.Single(choice => choice.GetAttribute("aria-current") == "true").ByTestId("budget-view-name").TextContent.ShouldBe("Whole plan");
    }

    [Test]
    public async Task AUnitsViewShowsItsLinesAndRentalProfitInTheGridAndTheMonthStrip()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={setup.Year}&view=rental:{setup.Unit.Id}&open=all", Cancellation)).DocumentAsync();
        IElement[] rows = [.. document.QuerySelectorAll("[data-testid='budget-line-row']")];
        IElement water = rows.Single(row => row.TextContent.Contains("Water", StringComparison.Ordinal));
        IElement recovery = rows.Single(row => row.TextContent.Contains("Utility recovery", StringComparison.Ordinal));

        ItShouldSelectOnlyThatUnit();
        ItShouldShowTheUnitsShareOfTheExpenseFromTheMonthItStarts();
        ItShouldShowTheUtilityRecoveryAsIncome();
        ItShouldShowTheRentalProfitInEachMonth();
        ItShouldShowTheYearsRentalProfit();
        ItShouldNotOfferTheWholePlansForm();

        void ItShouldSelectOnlyThatUnit()
        {
            IElement[] selected = [.. document.QuerySelectorAll("[data-testid='budget-view-choice'][aria-current='true']")];
            selected.Length.ShouldBe(1);
            Name(selected[0]).ShouldBe(setup.Unit.Name);
        }

        void ItShouldShowTheUnitsShareOfTheExpenseFromTheMonthItStarts()
        {
            IElement[] amounts = [.. water.QuerySelectorAll("[data-testid='budget-line-amount']")];
            amounts[4].PlannedText().ShouldStartWith(MoneyFormat.Number(0m));
            amounts[5].PlannedText().ShouldStartWith(MoneyFormat.Number(900m));
        }

        void ItShouldShowTheUtilityRecoveryAsIncome() =>
            recovery.QuerySelectorAll("[data-testid='budget-line-amount']")[5].PlannedText().ShouldStartWith(MoneyFormat.Number(1_500m));

        void ItShouldShowTheRentalProfitInEachMonth() => document.QuerySelectorAll("[data-testid='budget-month']").ShouldSatisfyAllConditions(
            months => months[4].ByTestId("budget-net").TextContent.ShouldContain(MoneyFormat.Number(1_500m)),
            months => months[5].ByTestId("budget-net").TextContent.ShouldContain(MoneyFormat.Number(600m)));

        void ItShouldShowTheYearsRentalProfit() =>
            document.ByTestId("budget-month-year").ByTestId("budget-net").TextContent.ShouldContain(MoneyFormat.Number(1_500m + (7 * 600m)));

        void ItShouldNotOfferTheWholePlansForm() =>
            document.QuerySelector("[data-testid='budget-category-edit']").ShouldBeNull();
    }

    [Test]
    public async Task AUnitThatDoesNotExistShowsTheWholePlan()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client);

        IHtmlDocument gone = await (await client.GetAsync($"/budgets?year={setup.Year}&view=rental:{Guid.NewGuid()}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument notAnId = await (await client.GetAsync($"/budgets?year={setup.Year}&view=rental:nobody&open=all", Cancellation)).DocumentAsync();

        foreach (IHtmlDocument document in new[] { gone, notAnId })
        {
            document.QuerySelector("[data-testid='budget-view-choice'][aria-current='true']")!.ByTestId("budget-view-name").TextContent.ShouldBe("Whole plan");
            document.QuerySelector("[data-testid='budget-category-edit']").ShouldNotBeNull();
        }
    }

    [Test]
    public async Task ARentalUnitInAYearWithNoBudgetIsNotInThePicker()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={TestYears.Next()}&open=all", Cancellation)).DocumentAsync();

        document.FindByTestId("budget-view-picker").ShouldBeNull();
    }

    private static string Name(IElement choice) => choice.ByTestId("budget-view-name").TextContent.Trim();

    private static string Net(IElement choice) => choice.ByTestId("budget-view-net").TextContent;

    // A year with Water at R3 000 from May and Utility recovery at R1 500 from May for a rental unit, which shares 30% of Water from June
    private static async Task<Setup> SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"Rental Page {Guid.NewGuid():N}");
        HttpResponseMessage unitResponse = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Garden flat {Guid.NewGuid():N}"[..20]), Cancellation);
        RentalUnitDto unit = (await unitResponse.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation)).ShouldNotBeNull();

        LineDto water = await AddLineAsync(client, year, new AddLineRequest(
            home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)));
        LineDto recovery = await AddLineAsync(client, year, new AddLineRequest(
            home.Id, "Utility recovery", LineDirection.Income, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true), RentalUnitId: unit.Id));
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(5, [new LineAmountDto(water.Id, 3_000), new LineAmountDto(recovery.Id, 1_500)]),
            Cancellation)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines/{water.Id}/rental-shares", new RentalShareRequest(unit.Id, 30m, 6), Cancellation)).EnsureSuccessStatusCode();

        return new Setup(year, unit);
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, AddLineRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/lines", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private sealed record Setup(int Year, RentalUnitDto Unit);
}
