using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The items of a receipt in a real browser, on a phone: saving the receipt, opening its items from the payment, and closing
/// back to it.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[NotInParallel("Receipts")]
[Category("E2E")]
public sealed class PurchasesBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberSavesAReceiptAndOpensItsItemsFromThePayment(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero)), Phone, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 3);
        foreach (int other in Enumerable.Range(1, 12))
        {
            await month.PlanAsync("Home", $"Cost {other}", LineDirection.Expense, 100);
        }

        await month.PlanAsync("Shopping", "Groceries", LineDirection.Expense, 1_000);
        Guid groceries = month.LineOf("Groceries");
        string payments = BudgetLinks.Line(year, 3, [month.CategoryOf("Home"), month.CategoryOf("Shopping")], groceries).Split('#')[0];
        Guid receipt = await ReadReceipts.AddAsync(
            app.Services,
            year,
            month.Anna,
            ReadReceipts.Reading(year, 80m, ("PNP TOM PRSV 450G", 34.99m, groceries), ("SASKO BRN 700G", 45.01m, groceries), ("ROLLS X6", null, groceries)),
            TestPhotos.Jpeg(400, 600),
            payments);

        await page.GotoAsync($"/receipts/{year}/{receipt}");
        await page.GetByTestId("budget-payment-save").ClickAsync();
        ILocator items = page.GetByTestId("budget-payment-items");
        await Expect(items).ToHaveTextAsync("3 items");
        await ItShouldNotScrollSideways();

        await items.ClickAsync();
        await ItShouldShowTheItems();
        await ItShouldNotScrollSideways();

        await page.GetByTestId("purchase-receipt-close").ClickAsync();
        await ItShouldBeBackAtThePayment();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldShowTheItems()
        {
            await Expect(page.GetByTestId("purchase-receipt-shop")).ToHaveTextAsync("Pick n Pay");
            await Expect(page.GetByTestId("purchase-receipt-item-text")).ToHaveTextAsync(["PNP TOM PRSV 450G", "SASKO BRN 700G", "ROLLS X6"]);
            await Expect(page.GetByTestId("purchase-receipt-item-size")).ToHaveTextAsync(["450G", "700G", "X6"]);
            await Expect(page.GetByTestId("purchase-receipt-item-price").Last).ToHaveTextAsync("Price not read");
        }

        async Task ItShouldBeBackAtThePayment()
        {
            await Expect(items).ToHaveTextAsync("3 items");
            await Expect(items).ToBeInViewportAsync(new() { Ratio = 1 });
        }

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }
}
