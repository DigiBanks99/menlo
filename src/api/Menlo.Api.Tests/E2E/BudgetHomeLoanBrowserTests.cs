using Menlo.Api.Tests.Fixtures;
using Menlo.Ui.Utilities;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The home loan set up from the budget's side rail, seen in the grid and on its page, planned again at another interest
/// rate, and removed, in a real browser on 15 January of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[NotInParallel(GlobalVariablesInTests.Key)]
[Category("E2E")]
public sealed class BudgetHomeLoanBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    [Test]
    public async Task AMemberSetsTheLoanUpSeesItInTheGridAndRemovesIt()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(year)));
        IPage page = app.Page;
        HomeLoanBudget budget = await HomeLoanInTests.CreateAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-rail-home-loan").ClickAsync();
        await ItShouldKeepWhatWasTypedWhenSomethingIsWrong();
        await page.GetByTestId("home-loan-months-left").FillAsync("240");
        await page.GetByTestId("home-loan-save").ClickAsync();
        await ItShouldShowTheLoan();

        await page.GetByTestId("home-loan-back").ClickAsync();
        await page.UrlMatchesAsync($"/budgets\\?year={year}$");
        await page.GotoAsync($"/budgets?year={year}&open=all");
        await ItShouldShowTheLoansLinesInTheGrid();

        await page.GetByTestId("budget-line-home-loan").First.ClickAsync();
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await page.GetByTestId("home-loan-remove").ClickAsync();
        await ItShouldKeepTheLinesWithoutTheLoan();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldKeepWhatWasTypedWhenSomethingIsWrong()
        {
            await page.UrlMatchesAsync($"{budget.Url}$");
            await FillAsync(page, budget, monthsLeft: "");
            await page.GetByTestId("home-loan-save").ClickAsync();
            await Expect(page.GetByTestId("home-loan-form")).ToContainTextAsync("Enter the months left");
            await Expect(page.GetByTestId("home-loan-owed")).ToHaveValueAsync("1000000");
            await Expect(page.GetByTestId("home-loan-capital")).ToHaveValueAsync(budget.Bond.ToString());
        }

        async Task ItShouldShowTheLoan()
        {
            await Expect(page.GetByText("The home loan is set up.")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("home-loan-figures")).ToContainTextAsync("240 months left");
            await Expect(page.GetByTestId("home-loan-month")).ToHaveCountAsync(12);
        }

        async Task ItShouldShowTheLoansLinesInTheGrid()
        {
            ILocator bond = page.GetByTestId("budget-line-row").Filter(new() { Has = page.GetByTestId("budget-line-name").GetByText("Bond", new() { Exact = true }) });
            await Expect(bond.GetByTestId("budget-line-layers").First).ToHaveTextAsync("L");
            await Expect(bond.GetByTestId("budget-line-amount").First).ToContainTextAsync(MoneyFormat.Rand(1_065.99m));
        }

        async Task ItShouldKeepTheLinesWithoutTheLoan()
        {
            await Expect(page.GetByText("The home loan is removed.")).ToBeVisibleAsync();
            await page.GotoAsync($"/budgets?year={year}&open=all");
            await Expect(page.GetByTestId("budget-line-home-loan")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-line-row").Filter(new() { HasText = "Interest" }).GetByTestId("budget-line-amount").First)
                .ToContainTextAsync(MoneyFormat.Rand(8_917.81m));
        }
    }

    [Test]
    [MatrixDataSource]
    public async Task TheFormAndThePageFitAPhone([Matrix(ColorScheme.Light, ColorScheme.Dark)] ColorScheme scheme)
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(year)), new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;
        HomeLoanBudget budget = await HomeLoanInTests.CreateAsync(app.Services, year);

        await page.GotoAsync(budget.Url);
        await ItShouldNotScrollSideways();
        await FillAsync(page, budget, monthsLeft: "240");
        await page.GetByTestId("home-loan-save").ClickAsync();
        await Expect(page.GetByTestId("home-loan-month")).ToHaveCountAsync(12);
        await ItShouldNotScrollSideways();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [MatrixDataSource]
    public async Task ANewInterestRateSaysTheNewRepaymentAndTheGridHasTheNewAmounts([Matrix(ColorScheme.Light, ColorScheme.Dark)] ColorScheme scheme)
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(year)), new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;
        HomeLoanBudget budget = await HomeLoanInTests.CreateAsync(app.Services, year);
        await page.GotoAsync(budget.Url);
        await FillAsync(page, budget, monthsLeft: "240");
        await page.GetByTestId("home-loan-save").ClickAsync();
        await Expect(page.GetByTestId("home-loan-month")).ToHaveCountAsync(12);

        await page.GotoAsync("/settings/global-variables");
        await page.GetByTestId("global-variable-interest-rate").GetByTestId("global-variable-change").ClickAsync();
        await page.GetByTestId("global-variable-percent").FillAsync("10,25");
        await page.GetByTestId("global-variable-counts-from").FillAsync($"{year}-01-01");
        await page.GetByTestId("global-variable-form").GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        await Expect(page.GetByTestId("mnl-toast").Last).ToContainTextAsync(new Regex(
            @"Your home loan repayment is planned at R\s9\s816 from January\. That is R\s168 a month less\."));
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        await page.GotoAsync($"/budgets?year={year}&open=all");
        await Expect(page.GetByTestId("budget-frame")).ToContainTextAsync(MoneyFormat.Rand(8_705.48m));

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    [MatrixDataSource]
    public async Task AnExtraPaymentIsRecordedAndAWithdrawalIsAddedAndRemovedOnAPhone([Matrix(ColorScheme.Light, ColorScheme.Dark)] ColorScheme scheme)
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(year)), new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;
        HomeLoanBudget budget = await HomeLoanInTests.CreateAsync(app.Services, year);
        await page.GotoAsync(budget.Url);
        await FillAsync(page, budget, monthsLeft: "240");
        await page.GetByTestId("home-loan-save").ClickAsync();
        await Expect(page.GetByTestId("home-loan-month")).ToHaveCountAsync(12);

        await RecordAnExtraPaymentAsync();
        await ItShouldSayTheRepaymentIsLess();
        await AddAWithdrawalAsync();
        await ItShouldListThemBothAndSayTheRepaymentIsMore();
        await RemoveTheWithdrawalAsync();
        await ItShouldListOnlyTheExtraPayment();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task RecordAnExtraPaymentAsync()
        {
            await page.GetByTestId("home-loan-extra-line").ClickAsync();
            ILocator row = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Extra payments" });
            await row.GetByTestId("budget-actual").First.ClickAsync();
            ILocator add = page.GetByTestId("budget-payments-add");
            await add.GetByTestId("budget-payment-amount").FillAsync("20000");
            await add.GetByTestId("budget-payment-save").ClickAsync();
        }

        async Task ItShouldSayTheRepaymentIsLess() => await Expect(page.GetByTestId("mnl-toast").Last).ToContainTextAsync(new Regex(
            @"Payment recorded\. Your home loan repayment is planned at R\s9\s785 from February\. That is R\s199 a month less\."));

        async Task AddAWithdrawalAsync()
        {
            await page.GotoAsync(budget.Url);
            await page.GetByTestId("home-loan-withdrawal-add").ClickAsync();
            await Expect(page.GetByTestId("home-loan-withdrawal-form")).ToContainTextAsync("On your statement, mark this row as Not a payment.");
            await page.GetByTestId("home-loan-withdrawal-amount").FillAsync("30000");
            await page.GetByTestId("home-loan-withdrawal-save").ClickAsync();
        }

        async Task ItShouldListThemBothAndSayTheRepaymentIsMore()
        {
            await Expect(page.GetByTestId("mnl-toast").Last).ToContainTextAsync("a month more.");
            await Expect(page.GetByTestId("home-loan-movement")).ToHaveCountAsync(2);
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        }

        async Task RemoveTheWithdrawalAsync()
        {
            page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
            await page.GetByTestId("home-loan-withdrawal-remove").ClickAsync();
        }

        async Task ItShouldListOnlyTheExtraPayment()
        {
            await Expect(page.GetByTestId("home-loan-movement")).ToHaveCountAsync(1);
            await Expect(page.GetByTestId("home-loan-movement")).ToContainTextAsync("Extra payment");
        }
    }

    // The capital on the line the budget has, and the rest on new lines
    private static async Task FillAsync(IPage page, HomeLoanBudget budget, string monthsLeft)
    {
        await page.GetByTestId("home-loan-owed").FillAsync("1000000");
        await page.GetByTestId("home-loan-months-left").FillAsync(monthsLeft);
        await page.GetByTestId("home-loan-capital").SelectOptionAsync(budget.Bond.ToString());
        await page.GetByTestId("home-loan-homeownersInsuranceAmount").FillAsync("1000");
        await page.GetByTestId("home-loan-monthlyFeeAmount").FillAsync("69");
    }
}
