using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Purchases;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Lib.Receipts.ValueObjects;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Ui.Receipts;

/// <summary>
/// Correcting a receipt's items on its check page, against PostgreSQL. A test posts the fields that are on the page, as a
/// browser would.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class ReceiptItemsTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    // R80 was paid. Bread is on Groceries and the bus card on Transport, and they come to R60.
    private static ReceiptReading Short(StatementHousehold home) =>
        ReadReceipts.Reading(home.Year, 80m, ("Bread", 30m, home.Groceries), ("Bus card", 30m, home.Transport));

    [Test]
    public async Task TheListIsFoldedWhenTheItemsAddUpAndOpenWhenTheyDont()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        IHtmlDocument addsUp = await OpenAsync(home, await AddAsync(home, ReadReceipts.Discounted(home.Year, home.Groceries, home.Transport)));
        IHtmlDocument doesnt = await OpenAsync(home, await AddAsync(home, Short(home)));
        IHtmlDocument unread = await OpenAsync(home, await AddAsync(home, ReceiptReading.Empty));

        (Summary(addsUp), IsOpen(addsUp)).ShouldBe(("4 items", false));
        (Summary(doesnt), IsOpen(doesnt)).ShouldBe(("2 items, R\u00A020.00 less than was paid", true));
        (Summary(unread), IsOpen(unread)).ShouldBe(("No items", false));
        Values(addsUp, "receipt-item-price").ShouldBe(["24.99", "89.99", "105.02", "62.95"]);
        Values(addsUp, "receipt-item-discount").ShouldBe(["20.00"]);
        Values(addsUp, "receipt-discount-amount").ShouldBe(["15.00"]);
        unread.FindByTestId("receipt-item-add").ShouldNotBeNull();
    }

    [Test]
    public async Task ACorrectedPriceChangesTheSplitsAndSendsOnlyTheSummary()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, Short(home));
        Fields page = Fields.Of(await OpenAsync(home, receipt));

        IHtmlDocument answer = await RefreshAsync(home, receipt, page.With("item-price", 0, "50"), "item");

        Splits(answer).ShouldBe([($"line:{home.Groceries}", "50.00"), ($"line:{home.Transport}", "30.00")]);
        answer.FindByTestId("receipt-check-messages").ShouldBeNull();
        answer.GetElementById("receipt-items-summary")!.TextContent.ShouldBe("2 items");
        answer.GetElementById("receipt-items-summary")!.GetAttribute("hx-swap-oob").ShouldBe("innerHTML");
        answer.FindByTestId("receipt-items").ShouldBeNull();
    }

    [Test]
    public async Task ItemsAreAddedRemovedAndPutBack()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, Short(home));
        Fields page = Fields.Of(await OpenAsync(home, receipt));

        IHtmlDocument removed = await RefreshAsync(home, receipt, page, "items-remove-0");
        IHtmlDocument undone = await RefreshAsync(home, receipt, Fields.Of(removed), "items-undo");
        IHtmlDocument added = await RefreshAsync(home, receipt, Fields.Of(undone), "items-add");
        IHtmlDocument filled = await RefreshAsync(home, receipt, Fields.Of(added).With("item-price", 2, "20,00"), "item");

        ItShouldTakeTheItemOutOfTheListAndItsSplit();
        ItShouldPutItBackWhereItWas();
        ItShouldAddAnEmptyRowThatTakesTheFocusAndIsNotCounted();
        ItShouldLeaveTheAddedItemUnsorted();

        void ItShouldTakeTheItemOutOfTheListAndItsSplit()
        {
            removed.ByTestId("receipt-items").GetAttribute("hx-swap-oob").ShouldBe("outerHTML");
            Values(removed, "receipt-item-text").ShouldBe(["Bus card"]);
            removed.ByTestId("receipt-items-undo").TextContent.ShouldContain("Bread removed.");
            Splits(removed).ShouldBe([($"line:{home.Transport}", "30.00"), (string.Empty, "50.00")]);
        }

        void ItShouldPutItBackWhereItWas()
        {
            Values(undone, "receipt-item-text").ShouldBe(["Bread", "Bus card"]);
            undone.FindByTestId("receipt-items-undo").ShouldBeNull();
            Splits(undone).First().ShouldBe(($"line:{home.Groceries}", "30.00"));
        }

        void ItShouldAddAnEmptyRowThatTakesTheFocusAndIsNotCounted()
        {
            added.QuerySelectorAll("[data-testid='receipt-item-text']")[2].HasAttribute("autofocus").ShouldBeTrue();
            Summary(added).ShouldBe("2 items, R\u00A020.00 less than was paid");
        }

        void ItShouldLeaveTheAddedItemUnsorted()
        {
            Splits(filled).Last().ShouldBe((string.Empty, "20.00"));
            filled.GetElementById("receipt-items-summary")!.TextContent.ShouldBe("3 items");
        }
    }

    [Test]
    public async Task ADiscountOnTheWholeReceiptIsAddedRemovedAndPutBack()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Reading(home.Year, 45m, ("Bread", 60m, home.Groceries)));

        IHtmlDocument added = await RefreshAsync(home, receipt, Fields.Of(await OpenAsync(home, receipt)), "items-add-discount");
        IHtmlDocument filled = await RefreshAsync(home, receipt, Fields.Of(added).With("discount-amount", 0, "15"), "item");
        IHtmlDocument removed = await RefreshAsync(home, receipt, Fields.Of(added).With("discount-amount", 0, "15"), "items-remove-discount-0");
        IHtmlDocument undone = await RefreshAsync(home, receipt, Fields.Of(removed), "items-undo");

        filled.GetElementById("receipt-items-summary")!.TextContent.ShouldBe("1 item");
        Summary(removed).ShouldBe("1 item, R\u00A015.00 more than was paid");
        removed.ByTestId("receipt-items-undo").TextContent.ShouldContain("Discount removed.");
        Values(undone, "receipt-discount-amount").ShouldBe(["15"]);
    }

    [Test]
    public async Task OnceASplitWasChangedCorrectionsLeaveTheSplitsAlone()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, Short(home));
        Fields page = Fields.Of(await OpenAsync(home, receipt));

        IHtmlDocument typedAmount = await RefreshAsync(home, receipt, page.With("split-amount", 0, "35.00").With("item-price", 0, "50"), "item");
        IHtmlDocument pickedLine = await RefreshAsync(home, receipt, page.With("split-target", 2, $"line:{home.Groceries}"), "split");
        IHtmlDocument afterwards = await RefreshAsync(home, receipt, page.After(pickedLine).With("item-price", 0, "50"), "item");
        IHtmlDocument addedSplit = await RefreshAsync(home, receipt, page, "add-split");
        IHtmlDocument stillThere = await RefreshAsync(home, receipt, page.After(addedSplit), "note");

        Splits(typedAmount).Select(split => split.Amount).ShouldBe(["35.00", "30.00", "20.00"]);
        typedAmount.GetElementById("receipt-items-summary")!.TextContent.ShouldBe("2 items");
        Splits(afterwards).ShouldBe([($"line:{home.Groceries}", "30.00"), ($"line:{home.Transport}", "30.00"), ($"line:{home.Groceries}", "20.00")]);
        Splits(stillThere).Length.ShouldBe(4);
    }

    [Test]
    public async Task ACorrectedAmountWorksTheSplitsOutAgainAndOpensTheList()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, Short(home));
        Fields page = Fields.Of(await OpenAsync(home, receipt));

        IHtmlDocument right = await RefreshAsync(home, receipt, page.With("amount", 0, "60"), "amount");
        IHtmlDocument wrong = await RefreshAsync(home, receipt, page.With("amount", 0, "50"), "amount");

        Splits(right).Length.ShouldBe(2);
        right.FindByTestId("receipt-items").ShouldBeNull();
        IsOpen(wrong).ShouldBeTrue();
        Summary(wrong).ShouldBe("2 items, R\u00A010.00 more than was paid");
    }

    [Test]
    public async Task APriceThatIsntAnAmountIsRefusedAtItsFieldAndTheRestStays()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, Short(home));
        Fields page = Fields.Of(await OpenAsync(home, receipt))
            .With("split-target", 2, $"line:{home.Groceries}").With("note", 0, "Corner Shop").With("item-text", 0, "Rye bread").With("item-price", 0, "abc");

        HttpResponseMessage response = await home.Client.HtmxAsync(HttpMethod.Post, $"{Page(home, receipt)}/payment", page.Posted());
        IHtmlDocument refused = await response.DocumentAsync();
        IHtmlDocument corrected = await RefreshAsync(home, receipt, Fields.Of(refused).With("item-price", 0, "50"), "item");

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.ByTestId("error-item-price-0").TextContent.ShouldBe("Enter the price, such as 24.99.");
        IsOpen(refused).ShouldBeTrue();
        Values(refused, "receipt-item-price").ShouldBe(["abc", "30.00"]);
        Values(refused, "receipt-item-text").ShouldBe(["Rye bread", "Bus card"]);
        ((IHtmlInputElement)refused.ByTestId("budget-payment-note")).Value.ShouldBe("Corner Shop");
        corrected.ByTestId("receipt-items").ShouldNotBeNull();
        corrected.FindByTestId("error-item-price-0").ShouldBeNull();
        (await home.PaymentsAsync(home.Groceries)).ShouldBeEmpty();
    }

    [Test]
    public async Task SavingKeepsTheCorrectedItemsWithSplitsThatFollowThem()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, Short(home));
        // The price was typed and saved at once, so the splits on the page are the old ones
        Fields page = Fields.Of(await OpenAsync(home, receipt)).With("item-text", 0, "Rye bread 700G").With("item-price", 0, "50");

        HttpResponseMessage saved = await home.Client.HtmxAsync(HttpMethod.Post, $"{Page(home, receipt)}/payment", page.Posted());
        Guid payment = (await home.PaymentsAsync(home.Groceries)).ShouldHaveSingleItem().PaymentId;
        PurchaseDto purchase = (await home.Client.GetFromJsonAsync<PurchaseDto>($"/api/budgets/{home.Year}/payments/{payment}/purchase", Cancellation))!;

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await home.PaymentsAsync(home.Groceries)).Single().SplitAmount.ShouldBe(50m);
        purchase.Items.Select(item => (item.Text, item.Price, item.LineId)).ShouldBe([("Rye bread 700G", 50m, home.Groceries), ("Bus card", 30m, home.Transport)]);
        purchase.Difference.ShouldBe(0m);
    }

    private static string Page(StatementHousehold home, Guid receipt) => $"/receipts/{home.Year}/{receipt}";

    private static Task<Guid> AddAsync(StatementHousehold home, ReceiptReading reading) =>
        ReadReceipts.AddAsync(home.Services, home.Year, home.Member, reading);

    private static async Task<IHtmlDocument> OpenAsync(StatementHousehold home, Guid receipt) =>
        await (await home.Client.GetAsync(Page(home, receipt), Cancellation)).DocumentAsync();

    private static async Task<IHtmlDocument> RefreshAsync(StatementHousehold home, Guid receipt, Fields fields, string changed)
    {
        HttpResponseMessage response = await home.Client.HtmxAsync(HttpMethod.Post, $"{Page(home, receipt)}/refresh", fields.Posted(KeyValuePair.Create("changed", changed)));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    private static string Summary(IHtmlDocument page) => page.ByTestId("receipt-items-summary").TextContent;

    private static bool IsOpen(IHtmlDocument page) => page.ByTestId("receipt-items-list").HasAttribute("open");

    private static string[] Values(IHtmlDocument page, string testId) =>
        [.. page.QuerySelectorAll($"[data-testid='{testId}']").Cast<IHtmlInputElement>().Select(input => input.Value)];

    private static (string Target, string Amount)[] Splits(IHtmlDocument page) =>
    [
        .. page.QuerySelectorAll("[data-testid='budget-payment-split']").Select(split => (
            ((IHtmlSelectElement)split.ByTestId("budget-payment-split-target")).Value,
            ((IHtmlInputElement?)split.FindByTestId("budget-payment-split-amount"))?.Value ?? string.Empty))
    ];

    // The fields of the payment form, those of the items beside it included, in the page's order
    private sealed record Fields(IReadOnlyList<KeyValuePair<string, string>> All)
    {
        public static Fields Of(IHtmlDocument page) => new(
        [
            .. page.QuerySelectorAll("#receipt-payment-form [name], [name][form='receipt-payment-form']").Select(field => new KeyValuePair<string, string>(
                field.GetAttribute("name")!,
                field is IHtmlSelectElement select ? select.Value : ((IHtmlInputElement)field).Value))
        ]);

        // What a browser has after an answer: the form is swapped, and the list only when it was sent
        public Fields After(IHtmlDocument answer) => answer.FindByTestId("receipt-items") is not null
            ? Of(answer)
            : new([.. Of(answer).All, .. All.Where(field => field.Key == "items" || field.Key.StartsWith("item-", StringComparison.Ordinal) || field.Key.StartsWith("discount-", StringComparison.Ordinal))]);

        public Fields With(string name, int index, string value)
        {
            List<KeyValuePair<string, string>> all = [.. All];
            int at = all.Select((field, position) => (field, position)).Where(field => field.field.Key == name).ElementAt(index).position;
            all[at] = new(name, value);
            return new(all);
        }

        public KeyValuePair<string, string>[] Posted(params KeyValuePair<string, string>[] more) => [.. All, .. more];
    }
}
