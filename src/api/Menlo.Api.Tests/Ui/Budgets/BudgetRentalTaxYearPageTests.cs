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
using System.Text.RegularExpressions;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The "Tax year" switch on a rental unit's view of the budget page, against a real PostgreSQL database: it shows the
/// unit's rental profit for the tax year, March to February, in the grid's place.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed partial class BudgetRentalTaxYearPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ARentalUnitsViewOffersTheSwitchAndKeepsTheGridWhileItIsOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={setup.Year}&view=rental:{setup.Unit.Id}&open=all", Cancellation)).DocumentAsync();
        IElement toggle = document.ByTestId("budget-tax-year-switch");

        toggle.TextContent.Trim().ShouldBe("Tax year");
        toggle.GetAttribute("href").ShouldBe($"/budgets?year={setup.Year}&view=rental:{setup.Unit.Id}&taxyear=1&open=all");
        toggle.GetAttribute("aria-pressed").ShouldBe("false");
        document.QuerySelector("[data-testid='budget-tax-year-month']").ShouldBeNull();
        document.QuerySelector("[data-testid='budget-line-row']").ShouldNotBeNull();
    }

    [Test]
    public async Task TheSwitchShowsTheUnitsTwelveMonthsWithTheirLabelsAndTheTotalInTheGridsPlace()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={setup.Year}&view=rental:{setup.Unit.Id}&taxyear=1&open=all", Cancellation)).DocumentAsync();
        IElement[] months = [.. document.QuerySelectorAll("[data-testid='budget-tax-year-month']")];

        ItShouldTitleTheTaxYear();
        ItShouldShowTwelveMonthsFromMarch();
        ItShouldShowTheMonthsRentalProfitAndWhereItComesFrom();
        ItShouldAddTheMonthsUpInTheTotal();
        ItShouldShowTheReportInPlaceOfTheGrid();
        ItShouldLinkBackToTheGrid();

        void ItShouldTitleTheTaxYear() =>
            document.ByTestId("budget-tax-year-title").TextContent.ShouldBe($"Tax year March {setup.Year} to February {setup.Year + 1}");

        void ItShouldShowTwelveMonthsFromMarch()
        {
            months.Length.ShouldBe(12);
            months[0].QuerySelector("th")!.TextContent.ShouldBe($"March {setup.Year}");
            months[11].QuerySelector("th")!.TextContent.ShouldBe($"February {setup.Year + 1}");
        }

        void ItShouldShowTheMonthsRentalProfitAndWhereItComesFrom()
        {
            // Nothing in March or April, R1 500 in May, then R600 a month once the 30% share of Water starts in June
            Amount(months[0]).ShouldBe(MoneyFormat.Number(0m));
            Amount(months[2]).ShouldBe(MoneyFormat.Number(1_500m));
            Amount(months[3]).ShouldBe(MoneyFormat.Number(600m));
            Amount(months[9]).ShouldBe(MoneyFormat.Number(600m));

            // The year's months are all ahead of the clock, so they are plan; a year with no budget would be projected
            months.Take(10).ShouldAllBe(month => month.GetAttribute("data-label") == "planned");
            months.Take(10).ShouldAllBe(month => month.ByTestId("budget-tax-year-label").TextContent == "Planned");
        }

        void ItShouldAddTheMonthsUpInTheTotal() =>
            document.ByTestId("budget-tax-year-total").TextContent.ShouldBe(
                MoneyFormat.Number(months.Sum(month => decimal.Parse(NonNumber().Replace(Amount(month), string.Empty), System.Globalization.CultureInfo.InvariantCulture))));

        void ItShouldShowTheReportInPlaceOfTheGrid() =>
            document.QuerySelector("[data-testid='budget-line-row']").ShouldBeNull();

        void ItShouldLinkBackToTheGrid()
        {
            IElement toggle = document.ByTestId("budget-tax-year-switch");
            toggle.GetAttribute("href").ShouldBe($"/budgets?year={setup.Year}&view=rental:{setup.Unit.Id}&open=all");
            toggle.GetAttribute("aria-pressed").ShouldBe("true");
        }
    }

    [Test]
    public async Task TheSwitchIsOnlyForARentalUnitsView()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client);

        foreach (string address in new[] { $"/budgets?year={setup.Year}&taxyear=1&open=all", $"/budgets?year={setup.Year}&view=household&taxyear=1&open=all", $"/budgets?year={setup.Year}&view=rental:{Guid.NewGuid()}&taxyear=1&open=all" })
        {
            IHtmlDocument document = await (await client.GetAsync(address, Cancellation)).DocumentAsync();

            document.QuerySelector("[data-testid='budget-tax-year']").ShouldBeNull();
            document.QuerySelector("[data-testid='budget-line-row']").ShouldNotBeNull();
        }
    }

    [Test]
    public async Task ChoosingAnotherViewRemovesTheTaxYear()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={setup.Year}&view=rental:{setup.Unit.Id}&taxyear=1&open=all", Cancellation)).DocumentAsync();
        IElement whole = document.QuerySelectorAll("[data-testid='budget-view-choice']").Single(choice => choice.ByTestId("budget-view-name").TextContent == "Whole plan");

        whole.GetAttribute("href").ShouldBe($"/budgets?year={setup.Year}&open=all");
    }

    [GeneratedRegex("[^0-9.-]")]
    private static partial Regex NonNumber();

    private static string Amount(IElement month) => month.ByTestId("budget-tax-year-amount").TextContent;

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
            displayName: $"Tax Year Page {Guid.NewGuid():N}");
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
