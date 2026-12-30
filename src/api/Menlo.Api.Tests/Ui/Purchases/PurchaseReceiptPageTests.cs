using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Api.Ui.Purchases;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using System.Net;

namespace Menlo.Api.Tests.Ui.Purchases;

/// <summary>
/// The items of a payment on the pages: how many there are on the payment's row, and the receipt they open.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class PurchaseReceiptPageTests(PostgresApiFixture fixture)
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task APaymentLinksToItsItemsWhichCloseBackToIt()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto payment = await SaveAsync(home, PaymentKind.ExpensePayment, ("PNP TOM PRSV 450G", 34.99m), ("Bread", null));
        string view = $"/budgets?year={home.Year}&open={home.Food}&pay={home.Groceries}-3";

        IElement row = (await home.PageAsync(view)).ByTestId("budget-payment");
        IHtmlDocument receipt = await home.PageAsync(row.ByTestId("budget-payment-items").GetAttribute("href")!);

        ItShouldSayHowManyThereAre();
        ItShouldWarnThatRemovingThePaymentRemovesThem();
        ItShouldShowTheReceipt();
        ItShouldCloseBackToThePayment();

        void ItShouldSayHowManyThereAre() => row.ByTestId("budget-payment-items").TextContent.Trim().ShouldBe("2 items");

        void ItShouldWarnThatRemovingThePaymentRemovesThem() =>
            row.ByTestId("budget-payment-remove").GetAttribute("hx-confirm")!.ShouldContain("and its 2 items?");

        void ItShouldShowTheReceipt()
        {
            receipt.ByTestId("purchase-receipt-shop").TextContent.ShouldBe("Pick n Pay");
            receipt.ByTestId("purchase-receipt-date").TextContent.ShouldBe($"14 March {home.Year}");
            Plain(receipt, "purchase-receipt-item-text").ShouldBe(["PNP TOM PRSV 450G", "Bread"]);
            Plain(receipt, "purchase-receipt-item-size").ShouldBe(["450G"]);
            Plain(receipt, "purchase-receipt-item-price").ShouldBe(["R 34.99", "Price not read"]);
            Plain(receipt, "purchase-receipt-total").ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                total => total.ShouldStartWith("Total paid"),
                total => total.ShouldEndWith("R 50.00"));
            receipt.FindByTestId("purchase-receipt-item-returned").ShouldBeNull();
            receipt.FindByTestId("purchase-receipt-item-sums").ShouldBeNull();
        }

        void ItShouldCloseBackToThePayment()
        {
            row.Id.ShouldNotBeNullOrEmpty();
            receipt.ByTestId("purchase-receipt-close").GetAttribute("href").ShouldBe($"{view}#{row.Id}");
        }
    }

    [Test]
    public async Task ARowPutBackByCancelStillClosesToThePageItIsOn()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto payment = await SaveAsync(home, PaymentKind.ExpensePayment, ("Bread", 50m));
        string url = $"/budgets/{home.Year}/lines/{home.Groceries}/months/3/payments/{payment.Id}";
        string view = $"/budgets?year={home.Year}&open=all&pay={home.Groceries}-3";

        string? onThePage = await ItemsUrlAsync($"https://localhost{view}");
        string? fromElsewhere = await ItemsUrlAsync("https://localhost/insights");

        onThePage.ShouldNotBeNull().ShouldContain(Uri.EscapeDataString($"{view}#"));
        fromElsewhere.ShouldNotBeNull().ShouldContain(Uri.EscapeDataString($"/budgets?year={home.Year}&pay={home.Groceries}-3#"));

        async Task<string?> ItemsUrlAsync(string current)
        {
            HttpRequestMessage request = new(HttpMethod.Get, url);
            request.Headers.Add("HX-Request", "true");
            request.Headers.Add("HX-Current-URL", current);
            IHtmlDocument row = await (await home.Client.SendAsync(request, Cancellation)).DocumentAsync();
            row.ByTestId("budget-payment-items").TextContent.Trim().ShouldBe("1 item");
            return row.ByTestId("budget-payment-items").GetAttribute("href");
        }
    }

    [Test]
    public async Task APaymentWithoutAPurchaseSaysItsItemsAreNotKnownButIncomeAndNothingThisMonthSayNothing()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await home.TypeInAsync(home.Groceries, new DateOnly(home.Year, 3, 1), 10m);
        await home.TypeInAsync(home.Groceries, new DateOnly(home.Year, 3, 2), 5m, kind: PaymentKind.Refund);
        await home.TypeInAsync(home.Salary, new DateOnly(home.Year, 3, 1), 10m, kind: PaymentKind.IncomePayment);
        (await home.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{home.Year}/lines/{home.Transport}/months/3/nothing-this-month", []))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        Plain(await PaymentsAsync(home.Groceries), "budget-payment-items-unknown").ShouldBe(["Items not known", "Items not known"]);
        foreach (Guid line in new[] { home.Salary, home.Transport })
        {
            IElement row = (await PaymentsAsync(line)).ByTestId("budget-payment");
            row.FindByTestId("budget-payment-items").ShouldBeNull();
            row.FindByTestId("budget-payment-items-unknown").ShouldBeNull();
        }

        Task<IHtmlDocument> PaymentsAsync(Guid line) => home.PageAsync($"/budgets?year={home.Year}&open=all&pay={line}-3");
    }

    [Test]
    public async Task TheItemsOfARefundAreReturned()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto refund = await SaveAsync(home, PaymentKind.Refund, ("Kettle", 20m), ("Cup", 30m));

        IHtmlDocument page = await home.PageAsync(await ReceiptUrlAsync(home));

        refund.Kind.ShouldBe(PaymentKind.Refund);
        Plain(page, "purchase-receipt-item-returned").ShouldBe(["Returned", "Returned"]);
        Plain(page, "purchase-receipt-item-price").ShouldBe(["R 20.00", "R 30.00"]);
        Plain(page, "purchase-receipt-total").ShouldHaveSingleItem().ShouldStartWith("Total paid back");
    }

    [Test]
    public async Task AReceiptWithDiscountsShowsHowItsItemsComeToTheTotal()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await SaveAsync(home, 247.95m, ReadReceipts.Discounted(home.Year, home.Groceries, home.Transport));

        IHtmlDocument page = await home.PageAsync(await ReceiptUrlAsync(home));

        Plain(page, "purchase-receipt-item-price").ShouldBe(["R 24.99", "R 105.02", "R 62.95"]);
        Rows("purchase-receipt-item-sums").ShouldBe(["Full price R 89.99", "Discount −R 20.00", "Paid R 69.99"]);
        Rows("purchase-receipt-sums").ShouldBe(["Items at full price R 282.95", "Discounts on items −R 20.00", "Discount on the whole receipt −R 15.00"]);
        page.FindByTestId("purchase-receipt-doesnt-add-up").ShouldBeNull();

        string[] Rows(string testId) =>
        [
            .. page.ByTestId(testId).QuerySelectorAll("li").Select(row => string.Join(' ', row.Children.Select(cell => cell.TextContent.Replace('\u00a0', ' '))))
        ];
    }

    [Test]
    public async Task AReceiptThatDoesntAddUpSaysSoOnThePageAndOnThePaymentsLink()
    {
        const string Problem = "Doesn't add up. The items come to R 20.00 more than was paid.";
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await SaveAsync(home, PaymentKind.ExpensePayment, ("Bread", 70m));

        IHtmlDocument budget = await home.PageAsync($"/budgets?year={home.Year}&open=all&pay={home.Groceries}-3");
        IHtmlDocument page = await home.PageAsync(await ReceiptUrlAsync(home));

        budget.ByTestId("budget-payment-items").TextContent.Trim().ShouldBe("1 item");
        budget.ByTestId("budget-payment-doesnt-add-up").GetAttribute("aria-label")!.Replace('\u00a0', ' ').ShouldBe(Problem);
        Plain(page, "purchase-receipt-doesnt-add-up").ShouldBe([Problem]);
    }

    [Test]
    [Arguments(5, false, "Doesn't add up. The items come to R 5.00 more than was paid.")]
    [Arguments(-5, false, "Doesn't add up. The items come to R 5.00 less than was paid.")]
    [Arguments(-5, true, "Doesn't add up. The items come to R 5.00 less than was paid back.")]
    [Arguments(0, false, null)]
    public void ADifferenceReadsInWords(int difference, bool isRefund, string? text) =>
        PurchasesPresentation.DoesntAddUp(difference, isRefund)?.Replace('\u00a0', ' ').ShouldBe(text);

    [Test]
    public async Task SomeoneWhoCanOnlyViewSeesThePageAndSomeoneWithoutARoleDoesNot()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await SaveAsync(home, PaymentKind.ExpensePayment, ("Bread", 50m));
        string url = await ReceiptUrlAsync(home);

        (await StatusAsync("Menlo.Reader")).ShouldBe(HttpStatusCode.OK);
        (await StatusAsync("Menlo.Other")).ShouldBe(HttpStatusCode.Forbidden);

        async Task<HttpStatusCode> StatusAsync(string role)
        {
            await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, role: role);
            using HttpClient client = factory.CreateClient(new() { AllowAutoRedirect = false });
            return (await client.GetAsync(url, Cancellation)).StatusCode;
        }
    }

    [Test]
    [Arguments("https://example.com/")]
    [Arguments("//example.com/")]
    [Arguments("/\t/example.com/")]
    [Arguments("")]
    public async Task CloseNeverLeavesMenlo(string view)
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await SaveAsync(home, PaymentKind.ExpensePayment, ("Bread", 50m));
        string path = (await ReceiptUrlAsync(home)).Split('?')[0];

        IHtmlDocument page = await home.PageAsync($"{path}?view={Uri.EscapeDataString(view)}");

        page.ByTestId("purchase-receipt-close").GetAttribute("href").ShouldBe("/budgets");
    }

    [Test]
    public async Task AReceiptThatIsNotThereIsNotFound()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, withBudget: false);

        HttpResponseMessage response = await home.Client.GetAsync($"/purchases/receipts/{Guid.NewGuid()}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task SaveAsync(StatementHousehold home, decimal total, ReceiptReading reading) => await home.PostAsync<PaymentDto>(
        $"/api/budgets/{home.Year}/receipts/{await ReadReceipts.AddAsync(home.Services, home.Year, home.Member, reading)}/payment",
        new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(home.Year, 3, 14), total, home.Member, null, [new(home.Groceries, null, total)]));

    private static async Task<PaymentDto> SaveAsync(StatementHousehold home, PaymentKind kind, params (string Text, decimal? Price)[] items)
    {
        ReceiptReading reading = ReadReceipts.Reading(home.Year, 50m, [.. items.Select(item => ((string?)item.Text, item.Price, (Guid?)home.Groceries))]);
        Guid receipt = await ReadReceipts.AddAsync(home.Services, home.Year, home.Member, reading);

        return await home.PostAsync<PaymentDto>(
            $"/api/budgets/{home.Year}/receipts/{receipt}/payment",
            new RecordPaymentRequest(kind, new DateOnly(home.Year, 3, 14), 50m, home.Member, null, [new(home.Groceries, null, 50m)]));
    }

    private static async Task<string> ReceiptUrlAsync(StatementHousehold home) =>
        $"/purchases/receipts/{(await home.PaymentsAsync(home.Groceries)).Single().Purchase!.Id}";

    private static string[] Plain(IParentNode page, string testId) =>
        [.. page.QuerySelectorAll($"[data-testid='{testId}']").Select(element => element.TextContent.Replace('\u00a0', ' ').Trim())];
}
