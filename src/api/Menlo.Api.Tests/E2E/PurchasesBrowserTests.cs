using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Application.Purchases;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The items of a receipt in a real browser, on a phone: saving the receipt, opening its items from the payment, closing back
/// to it, sorting the items into products from Home, and finding and correcting a product.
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
    public async Task AMemberChecksAReceiptWithDiscountsAndSeesHowItAddsUp(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero)), Phone, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 3);
        await month.PlanAsync("Shopping", "Groceries", LineDirection.Expense, 1_000);
        await month.PlanAsync("Shopping", "Household", LineDirection.Expense, 500);
        Guid groceries = month.LineOf("Groceries");
        Guid receipt = await ReadReceipts.AddAsync(
            app.Services,
            year,
            month.Anna,
            ReadReceipts.Discounted(year, groceries, month.LineOf("Household")),
            TestPhotos.Jpeg(400, 600),
            BudgetLinks.Line(year, 3, [month.CategoryOf("Shopping")], groceries).Split('#')[0]);

        await page.GotoAsync($"/receipts/{year}/{receipt}");
        await Expect(page.GetByTestId("receipt-check-shared-discount")).ToHaveTextAsync("The discount of R 15.00 is shared over the splits");
        await Expect(page.GetByTestId("receipt-check-message")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("budget-payment-split-amount")).ToHaveCountAsync(2);
        await Expect(page.GetByTestId("budget-payment-split-amount").First).ToHaveValueAsync("188.59");
        await Expect(page.GetByTestId("budget-payment-split-amount").Last).ToHaveValueAsync("59.36");
        await ItShouldNotScrollSideways();

        await page.GetByTestId("budget-payment-save").ClickAsync();
        await page.GetByTestId("budget-payment-items").ClickAsync();
        await Expect(page.GetByTestId("purchase-receipt-item-sums").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            ["Full price R 89.99", "Discount −R 20.00", "Paid R 69.99"]);
        await Expect(page.GetByTestId("purchase-receipt-sums").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
        [
            "Items at full price R 282.95",
            "Discounts on items −R 20.00",
            "Discount on the whole receipt −R 15.00"
        ]);
        await Expect(page.GetByTestId("purchase-receipt-total")).ToContainTextAsync("R 247.95");
        await Expect(page.GetByTestId("purchase-receipt-doesnt-add-up")).ToHaveCountAsync(0);
        await ItShouldNotScrollSideways();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberCorrectsItemsThatDontAddUpWithTheKeyboard(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero)), Phone, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 3);
        await month.PlanAsync("Shopping", "Groceries", LineDirection.Expense, 1_000);
        await month.PlanAsync("Shopping", "Household", LineDirection.Expense, 500);
        Guid groceries = month.LineOf("Groceries");
        Guid receipt = await ReadReceipts.AddAsync(
            app.Services,
            year,
            month.Anna,
            ReadReceipts.Reading(year, 100m, ("PNP TOM PRSV 450G", 34.99m, groceries), ("PNP SOFT 2PLY 18", 45.01m, month.LineOf("Household"))),
            TestPhotos.Jpeg(400, 600),
            BudgetLinks.Line(year, 3, [month.CategoryOf("Shopping")], groceries).Split('#')[0]);
        ILocator summary = page.GetByTestId("receipt-items-summary");
        ILocator prices = page.GetByTestId("receipt-item-price");
        ILocator amounts = page.GetByTestId("budget-payment-split-amount");

        await page.GotoAsync($"/receipts/{year}/{receipt}");
        await Expect(summary).ToHaveTextAsync("2 items, R 20.00 less than was paid");
        await Expect(prices.First).ToBeVisibleAsync();
        await Expect(amounts).ToHaveCountAsync(3);
        await ItShouldNotScrollSideways();

        await TabToAsync(prices.First);
        await page.Keyboard.TypeAsync("54.99");
        await page.Keyboard.PressAsync("Tab");
        await Expect(summary).ToHaveTextAsync("2 items");
        await Expect(amounts).ToHaveCountAsync(2);
        await Expect(amounts.First).ToHaveValueAsync("54.99");
        await Expect(page.GetByTestId("receipt-check-message")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("receipt-item-remove").First).ToBeFocusedAsync();

        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("receipt-items-undo-button")).ToBeFocusedAsync();
        await Expect(page.GetByTestId("receipt-item")).ToHaveCountAsync(1);
        await ItShouldNotScrollSideways();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("receipt-item")).ToHaveCountAsync(2);
        await Expect(prices.First).ToHaveValueAsync("54.99");
        await Expect(page.GetByTestId("receipt-item-text").First).ToBeFocusedAsync();

        await TabToAsync(page.GetByTestId("budget-payment-save"));
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("budget-payment-items")).ToHaveTextAsync("2 items");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task TabToAsync(ILocator target)
        {
            await app.HtmxIdleAsync();
            for (int tabs = 0; tabs < 60 && !await target.EvaluateAsync<bool>("element => element === document.activeElement"); tabs++)
            {
                await page.Keyboard.PressAsync("Tab");
            }

            await Expect(target).ToBeFocusedAsync();
        }

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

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

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberSortsAnItemFromHomeWithTheKeyboard(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero)), Phone, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 3);
        await month.PlanAsync("Shopping", "Groceries", LineDirection.Expense, 1_000);
        Guid groceries = month.LineOf("Groceries");
        Guid receipt = await ReadReceipts.AddAsync(
            app.Services,
            year,
            month.Anna,
            ReadReceipts.Reading(year, 80m, ("PNP TOM PRSV 450G", 34.99m, groceries), ("SASKO BRN 700G", 25.01m, groceries), ("ROLLS X6", 20m, groceries)),
            TestPhotos.Jpeg(400, 600));
        ILocator title = page.GetByTestId("purchases-title");
        ILocator text = page.GetByTestId("purchases-text");

        await page.GotoAsync($"/receipts/{year}/{receipt}");
        await page.GetByTestId("budget-payment-save").ClickAsync();
        await Expect(page.GetByText("Payment recorded.")).ToBeVisibleAsync();
        await page.GotoAsync("/");
        await Expect(page.GetByTestId("mnl-task-panel-open").GetByRole(AriaRole.Heading)).ToHaveTextAsync("3 items to sort");
        await PressAsync(page.GetByTestId("home-task-action"));
        await Expect(title).ToHaveTextAsync("3 items to sort");
        await Expect(text).ToHaveTextAsync("PNP TOM PRSV 450G");
        await ItShouldNotScrollSideways();

        await PressAsync(page.GetByTestId("purchases-new"));
        await Expect(page.GetByTestId("purchases-new-name")).ToBeFocusedAsync();
        await ItShouldNotScrollSideways();
        await page.Keyboard.TypeAsync("Tomato pur\u00e9e");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Tab");
        await Expect(page.GetByTestId("purchases-new-group-name")).ToBeFocusedAsync();
        await page.Keyboard.TypeAsync("Pasta night");
        await page.Keyboard.PressAsync("Enter");
        await Expect(title).ToHaveTextAsync("2 items to sort");
        await Expect(title).ToBeFocusedAsync();
        await Expect(text).ToHaveTextAsync("SASKO BRN 700G");

        await PressAsync(page.GetByTestId("purchases-undo"));
        await Expect(title).ToHaveTextAsync("3 items to sort");
        await Expect(title).ToBeFocusedAsync();
        await Expect(text).ToHaveTextAsync("PNP TOM PRSV 450G");
        await PressAsync(page.GetByTestId("purchases-new"));
        await Expect(page.GetByTestId("purchases-new-group").Locator("option", new() { HasTextString = "Pasta night" })).ToHaveCountAsync(0);
        await PressAsync(page.GetByTestId("purchases-back"));
        await Expect(title).ToBeFocusedAsync();

        await PressAsync(page.Locator("#purchases-mark-2"));
        await Expect(text).ToHaveTextAsync("SASKO BRN 700G");
        await PressAsync(page.GetByTestId("purchases-see-receipt"));
        await Expect(page.GetByTestId("purchase-receipt-item-marked")).ToBeInViewportAsync();
        await ItShouldNotScrollSideways();
        await PressAsync(page.GetByTestId("purchase-receipt-close"));
        await Expect(text).ToHaveTextAsync("SASKO BRN 700G");

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        // Tabs to it the way a person would, so what Tab can't reach fails here
        async Task PressAsync(ILocator target)
        {
            await Expect(target).ToBeVisibleAsync();
            await app.HtmxIdleAsync();
            for (int tabs = 0; tabs < 60 && !await target.EvaluateAsync<bool>("element => element === document.activeElement"); tabs++)
            {
                await page.Keyboard.PressAsync("Tab");
            }

            await Expect(target).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Enter");
        }

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberSortsAnItemByTappingTheFirstLikelyProduct(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero)), Phone, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 3);
        await month.PlanAsync("Shopping", "Groceries", LineDirection.Expense, 1_000);
        Guid groceries = month.LineOf("Groceries");
        Guid receipt = await ReadReceipts.AddAsync(
            app.Services,
            year,
            month.Anna,
            ReadReceipts.Reading(year, 80m, ("PNP TOM PRSV 450G", 34.99m, groceries), ("SASKO BRN BREAD 700G", 45.01m, groceries)),
            TestPhotos.Jpeg(400, 600));
        await AddProductsAsync("Tom preserve", "Tomatoes", "Tomato sauce", "Tomato pur\u00e9e", "Brown bread");
        ILocator likely = page.GetByTestId("purchases-likely");

        await page.GotoAsync($"/receipts/{year}/{receipt}");
        await page.GetByTestId("budget-payment-save").ClickAsync();
        await Expect(page.GetByText("Payment recorded.")).ToBeVisibleAsync();
        await page.GotoAsync("/purchases");
        await Expect(likely.Filter(new() { Visible = true })).ToHaveCountAsync(3);
        await ItShouldNotScrollSideways();
        await page.GetByTestId("purchases-likely-more").GetByText("More", new() { Exact = true }).ClickAsync();
        await Expect(likely.Filter(new() { Visible = true })).ToHaveCountAsync(4);
        await ItShouldNotScrollSideways();
        await likely.First.ClickAsync();

        await Expect(page.GetByTestId("mnl-toast")).ToContainTextAsync("Tom preserve, 1 item");
        await Expect(page.GetByTestId("purchases-title")).ToHaveTextAsync("1 item to sort");
        await Expect(page.GetByTestId("purchases-title")).ToBeFocusedAsync();
        await Expect(page.GetByTestId("purchases-text")).ToHaveTextAsync("SASKO BRN BREAD 700G");
        await Expect(likely.First).ToHaveTextAsync("Brown bread");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task AddProductsAsync(params string[] names)
        {
            using IServiceScope scope = app.Services.CreateScope();
            IPurchaseContext context = scope.ServiceProvider.GetRequiredService<IPurchaseContext>();
            context.Products.AddRange(names.Select(name => Product.Create(name, null).Value));
            await context.SaveChangesAsync();
        }

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberFindsAProductByATextJoinsItWithAnotherAndMovesAnItem(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero)), Phone, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 3);
        await month.PlanAsync("Shopping", "Groceries", LineDirection.Expense, 1_000);
        Guid groceries = month.LineOf("Groceries");
        Guid receipt = await ReadReceipts.AddAsync(
            app.Services,
            year,
            month.Anna,
            ReadReceipts.Reading(year, 80m, ("SRVT LRG 50S", 34.99m, groceries), ("PPR NPKN 100S", 25.01m, groceries), ("FOIL HVY DTY", 20m, groceries)),
            TestPhotos.Jpeg(400, 600));
        ILocator found = page.GetByTestId("purchases-found-title");

        await page.GotoAsync($"/receipts/{year}/{receipt}");
        await page.GetByTestId("budget-payment-save").ClickAsync();
        await Expect(page.GetByText("Payment recorded.")).ToBeVisibleAsync();
        await page.GotoAsync("/purchases");
        await Expect(page.GetByTestId("purchases-month")).ToHaveTextAsync("This month you sorted 0 of 3 items");
        await SortAsync("Serviettes");
        await Expect(page.GetByTestId("purchases-month")).ToHaveTextAsync("This month you sorted 1 of 3 items");
        await Expect(page.GetByTestId("purchases-group").First).ToContainTextAsync("No group yet");
        await SortAsync("Paper napkins");
        await SortAsync("Foil");
        await Expect(page.GetByTestId("purchases-title")).ToHaveTextAsync("Everything is sorted");
        await ItShouldNotScrollSideways();

        await page.GetByTestId("purchases-q").PressSequentiallyAsync("srvt");
        await Expect(page.GetByTestId("purchases-found-text")).ToHaveTextAsync("SRVT LRG");
        await Expect(page.GetByTestId("purchases-q")).ToBeFocusedAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/purchases\\?q=srvt$"));
        await ItShouldNotScrollSideways();
        await page.GetByTestId("purchases-found-product").ClickAsync();
        await Expect(page.GetByTestId("product-name")).ToHaveTextAsync("Serviettes");
        await ItShouldNotScrollSideways();

        await page.GetByTestId("product-rename").ClickAsync();
        await Expect(page.GetByTestId("correction-name").And(page.GetByRole(AriaRole.Textbox))).ToBeFocusedAsync();
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Name" }).FillAsync("Napkins");
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("product-name")).ToHaveTextAsync("Napkins");
        await Expect(page.GetByTestId("correction-panel")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("product-rename")).ToBeFocusedAsync();
        await Expect(page).ToHaveTitleAsync("Napkins \u00b7 Menlo");

        await page.GetByTestId("product-join").ClickAsync();
        await page.GetByTestId("correction-search").FillAsync("paper");
        await Expect(page.GetByTestId("purchases-product")).ToHaveCountAsync(1);
        await page.GetByTestId("purchases-product").ClickAsync();
        await Expect(page.GetByTestId("correction-afterwards")).ToHaveTextAsync("1 item and 1 text go to Paper napkins. Napkins disappears.");
        await Expect(page.GetByTestId("correction-question")).ToBeFocusedAsync();
        await ItShouldNotScrollSideways();
        await page.GetByTestId("correction-join").ClickAsync();
        await Expect(page.GetByTestId("product-name")).ToHaveTextAsync("Paper napkins");
        await Expect(page.GetByText("Napkins is now part of Paper napkins.")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("product-item-text")).ToHaveTextAsync(["SRVT LRG 50S", "PPR NPKN 100S"]);
        await page.GetByTestId("product-spellings").ClickAsync();
        await Expect(page.GetByTestId("product-spelling-text").First).ToBeVisibleAsync();
        await ItShouldNotScrollSideways();

        await page.GetByTestId("product-item-move").First.ClickAsync();
        await page.GetByTestId("purchases-product").Filter(new() { HasText = "Foil" }).ClickAsync();
        await Expect(page.GetByTestId("product-item-text")).ToHaveTextAsync(["PPR NPKN 100S"]);
        await Expect(page.GetByTestId("product-items-title")).ToBeFocusedAsync();

        await page.GetByTestId("product-back").ClickAsync();
        await Expect(found).ToHaveTextAsync("Search for \u201csrvt\u201d");
        await page.GetByTestId("purchases-q").FillAsync("");
        await Expect(found).ToHaveTextAsync("Browse by group");
        await page.GetByTestId("purchases-group").First.ClickAsync();
        await Expect(found).ToHaveTextAsync("No group yet");
        await Expect(found).ToBeFocusedAsync();
        await Expect(page.GetByTestId("purchases-found-name")).ToHaveTextAsync(["Foil", "Paper napkins"]);
        await page.GetByTestId("purchases-all-groups").ClickAsync();
        await page.GetByTestId("purchases-manage-groups").ClickAsync();
        await Expect(page.GetByTestId("product-groups-title")).ToBeVisibleAsync();
        await ItShouldNotScrollSideways();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task SortAsync(string name)
        {
            await page.GetByTestId("purchases-new").ClickAsync();
            await page.GetByTestId("purchases-new-name").FillAsync(name);
            await page.Keyboard.PressAsync("Enter");
            await Expect(page.GetByTestId("mnl-toast").Filter(new() { HasText = $"{name}, 1 item" })).ToBeVisibleAsync();
            await app.HtmxIdleAsync();
        }

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberCorrectsWhatMenloMatchedForEveryItemLikeIt(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero)), Phone, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 3);
        await month.PlanAsync("Shopping", "Groceries", LineDirection.Expense, 1_000);
        Guid groceries = month.LineOf("Groceries");
        Guid receipt = await ReadReceipts.AddAsync(
            app.Services,
            year,
            month.Anna,
            ReadReceipts.Reading(year, 80m, ("PNP TOM PRSV 450G", 34.99m, groceries), ("PNP TOM PRSV 1KG", 44.01m, groceries), ("CARRIER BAG", 1m, groceries)),
            TestPhotos.Jpeg(400, 600));
        await page.GotoAsync($"/receipts/{year}/{receipt}");
        await page.GetByTestId("budget-payment-save").ClickAsync();
        await Expect(page.GetByText("Payment recorded.")).ToBeVisibleAsync();
        Guid purchase = await MatchAsync("Sauces");
        ILocator products = page.GetByTestId("purchase-receipt-item-product");
        ILocator byMenlo = page.GetByTestId("purchase-receipt-item-by-menlo");
        ILocator every = page.GetByRole(AriaRole.Checkbox);

        await page.GotoAsync($"/purchases/receipts/{purchase}");
        await Expect(products).ToHaveTextAsync(["Sauces", "Sauces", "Sauces"]);
        await Expect(byMenlo).ToHaveTextAsync(["Matched by Menlo", "Matched by Menlo", "Matched by Menlo"]);
        await ItShouldNotScrollSideways();

        await page.GetByTestId("purchase-receipt-item-move").First.ClickAsync();
        await Expect(page.GetByLabel("Use this for every PNP TOM PRSV at Pick n Pay")).Not.ToBeCheckedAsync();
        await page.GetByText("Use this for every PNP TOM PRSV at Pick n Pay").ClickAsync();
        await Expect(every).ToBeCheckedAsync();
        await ItShouldNotScrollSideways();
        await page.GetByTestId("purchases-product").Filter(new() { HasText = "Tomato jam" }).ClickAsync();
        await Expect(products).ToHaveTextAsync(["Tomato jam", "Tomato jam", "Sauces"]);
        await Expect(byMenlo).ToHaveCountAsync(1);
        await Expect(page).ToHaveURLAsync(new Regex($"/purchases/receipts/{purchase}$"));

        await page.GetByTestId("purchase-receipt-item-move").ClickAsync();
        await page.GetByText("Use this for every CARRIER BAG at Pick n Pay").ClickAsync();
        await Expect(every).ToBeCheckedAsync();
        await page.GetByTestId("correction-not-a-product").ClickAsync();
        await Expect(products).ToHaveTextAsync(["Tomato jam", "Tomato jam", "Not a product"]);
        await Expect(byMenlo).ToHaveCountAsync(0);
        (await SpellingsAsync()).ShouldBe(["CARRIER BAG", "PNP TOM PRSV"]);
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        // As the worker does it, which needs a model
        async Task<Guid> MatchAsync(string name)
        {
            using IServiceScope scope = app.Services.CreateScope();
            IPurchaseContext context = scope.ServiceProvider.GetRequiredService<IPurchaseContext>();
            Purchase bought = await context.Purchases.SingleAsync();
            Product product = Product.Create(name, null).Value;
            context.Products.AddRange(product, Product.Create("Tomato jam", null).Value);
            context.ItemMatches.AddRange(bought.Items.Select(item => ItemMatch.Found(new PurchasedItemId(bought.Id, item.Position), product.Id)));
            await context.SaveChangesAsync();
            return bought.Id.Value;
        }

        async Task<List<string>> SpellingsAsync()
        {
            using IServiceScope scope = app.Services.CreateScope();
            List<Spelling> spellings = await scope.ServiceProvider.GetRequiredService<IPurchaseContext>().Spellings.ToListAsync();
            return [.. spellings.Select(spelling => $"{spelling.Text}").Order(StringComparer.Ordinal)];
        }

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }
}
