using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Purchases;
using Menlo.Api.Receipts;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Statements;
using Menlo.Api.Tests.Ui;
using Menlo.Application.Common;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Purchases;

/// <summary>
/// What was bought with a payment, against PostgreSQL: it is kept when a receipt is saved, it stays as it was, and it goes
/// with the payment.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class PurchaseTests(PostgresApiFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task SavingAReceiptKeepsItsItemsAndRemovesThePhotos()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Reading(
            home.Year,
            80m,
            ("PNP TOM PRSV 450G", 34.99m, home.Groceries),
            (null, 15.01m, home.Groceries),
            ("Bus card", 30m, home.Transport),
            ("ROLLS X6", null, null),
            (null, null, null)));

        PaymentDto payment = await SaveAsync(home, receipt, Payment(home, 80m, (home.Groceries, 50m), (home.Transport, 30m)) with { Note = "Weekly shop" });
        PurchaseDto purchase = await PurchaseAsync(home, payment);
        HttpStatusCode photo = (await home.Client.GetAsync($"/api/budgets/{home.Year}/receipts/{receipt}/photos/1", Cancellation)).StatusCode;
        MonthPaymentDto listed = (await home.PaymentsAsync(home.Transport)).ShouldHaveSingleItem();
        IReadOnlyList<MonthPaymentDto> inCategory = (await home.Client.GetFromJsonAsync<List<MonthPaymentDto>>(
            $"/api/budgets/{home.Year}/categories/{home.Food}/months/3/payments", Cancellation))!;

        ItShouldKeepThePurchase();
        ItShouldKeepWhatWasReadOfEachItem();
        ItShouldCountTheItemsInThePaymentLists();
        photo.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldKeepThePurchase() => purchase.ShouldSatisfyAllConditions(
            p => p.PaymentId.ShouldBe(payment.Id),
            p => p.Source.ShouldBe(PurchaseSource.Receipt),
            p => p.Shop.ShouldBe("Pick n Pay"),
            p => p.Date.ShouldBe(new DateOnly(home.Year, 3, 15)),
            p => p.IsRefund.ShouldBeFalse(),
            p => p.Total.ShouldBe(80m));

        void ItShouldKeepWhatWasReadOfEachItem() => purchase.Items.ShouldBe(
        [
            new(1, "PNP TOM PRSV 450G", "450G", 34.99m, home.Groceries, null, 34.99m),
            new(2, null, null, 15.01m, home.Groceries, null, 15.01m),
            new(3, "Bus card", null, 30m, home.Transport, null, 30m),
            new(4, "ROLLS X6", "X6", null, null, null, null)
        ]);

        void ItShouldCountTheItemsInThePaymentLists()
        {
            listed.Purchase.ShouldBe(new PaymentPurchaseDto(purchase.Id, 4, 0m));
            inCategory.ShouldHaveSingleItem().Purchase.ShouldBe(new PaymentPurchaseDto(purchase.Id, 4, 0m));
        }
    }

    [Test]
    public async Task TheNoteIsTheShopWhenNoMerchantWasRead()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Reading(home.Year, 50m, ("Bread", 50m, home.Groceries)) with { Merchant = null });

        PaymentDto payment = await SaveAsync(home, receipt, Payment(home, 50m, (home.Groceries, 50m)) with { Note = "Corner Shop" });

        (await PurchaseAsync(home, payment)).Shop.ShouldBe("Corner Shop");
    }

    [Test]
    public async Task ARefusedPaymentKeepsTheReceiptAndNoPurchase()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Reading(home.Year, 80m, ("Bread", 80m, home.Groceries)));
        int before = await PurchasesStoredAsync(home);

        HttpResponseMessage refused = await home.Client.PostAsJsonAsync(
            $"/api/budgets/{home.Year}/receipts/{receipt}/payment", Payment(home, 80m, (home.Groceries, 50m)), Cancellation);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PurchasesStoredAsync(home)).ShouldBe(before);
        (await home.Client.GetAsync($"/api/budgets/{home.Year}/receipts/{receipt}/photos/1", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task APaymentWhoseItemsWereNotReadHasNoPurchase()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto typed = await home.TypeInAsync(home.Groceries, new DateOnly(home.Year, 3, 1), 10m);
        PaymentDto unread = await SaveAsync(home, await AddAsync(home, ReceiptReading.Empty), Payment(home, 20m, (home.Groceries, 20m)));
        PaymentDto totalOnly = await SaveAsync(home, await AddAsync(home, ReadReceipts.Reading(home.Year, 30m)), Payment(home, 30m, (home.Groceries, 30m)));

        foreach (Guid id in new[] { typed.Id, unread.Id, totalOnly.Id, Guid.NewGuid() })
        {
            (await home.Client.GetAsync(PurchaseUrl(home, id), Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        (await home.PaymentsAsync(home.Groceries)).Select(payment => payment.Purchase).ShouldBe([null, null, null]);
    }

    [Test]
    public async Task RemovingThePaymentOrItsBudgetRemovesThePurchase()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto first = await SaveBreadAsync(home, 50m);
        PaymentDto second = await SaveBreadAsync(home, 60m);

        (await home.Client.DeleteAsync($"/api/budgets/{home.Year}/payments/{first.Id}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (int, int) afterThePayment = (await ItemsStoredAsync(home, first), await ItemsStoredAsync(home, second));
        await DeleteTheBudgetInTheDatabaseAsync(home);
        int afterTheBudget = await ItemsStoredAsync(home, second);

        afterThePayment.ShouldBe((0, 1));
        afterTheBudget.ShouldBe(0);
    }

    [Test]
    public async Task ChangingThePaymentChangesNoItemAndRemovingItsOldLineOnlyForgetsTheLine()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto payment = await SaveBreadAsync(home, 50m);
        PurchaseDto before = await PurchaseAsync(home, payment);

        HttpResponseMessage changed = await home.Client.PutAsJsonAsync(
            $"/api/budgets/{home.Year}/payments/{payment.Id}",
            new ChangePaymentRequest(PaymentKind.ExpensePayment, new DateOnly(home.Year, 4, 1), 75m, null, "Moved", [new(home.Transport, null, 75m)]),
            Cancellation);
        PurchaseDto after = await PurchaseAsync(home, payment);
        (await home.Client.DeleteAsync($"/api/budgets/{home.Year}/lines/{home.Groceries}", Cancellation)).IsSuccessStatusCode.ShouldBeTrue();
        PurchaseDto withoutTheLine = await PurchaseAsync(home, payment);

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (after with { Items = before.Items, Discounts = before.Discounts }).ShouldBe(before);
        after.Items.ShouldBe(before.Items);
        withoutTheLine.Items.ShouldBe([before.Items[0] with { LineId = null }]);
    }

    [Test]
    public async Task AStatementRowMatchedToThePaymentLeavesItsItemsAlone()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto payment = await SaveBreadAsync(home, 50m);
        PurchaseDto before = await PurchaseAsync(home, payment);
        string statement = await home.UploadAsync(home.Cheque().Row("16 Mar", "Pick n Pay", "50.00"));
        IHtmlDocument review = await home.PageAsync(statement);

        (await home.ConfirmAsync(statement, review)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        StatementHousehold.OutcomesOf(review).ShouldHaveSingleItem()!.ShouldStartWith("Same as 15 Mar, ");
        (await PurchaseAsync(home, payment)).Items.ShouldBe(before.Items);
        (await home.PaymentsAsync(home.Groceries)).ShouldHaveSingleItem().Purchase.ShouldBe(new PaymentPurchaseDto(before.Id, 1, 0m));
    }

    [Test]
    public async Task ARefundKeepsPositivePricesOfReturnedItems()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Reading(home.Year, 50m, ("Kettle", 50m, home.Groceries)) with { IsRefund = true });

        PaymentDto payment = await SaveAsync(home, receipt, Payment(home, 50m, (home.Groceries, 50m)) with { Kind = PaymentKind.Refund });

        PurchaseDto purchase = await PurchaseAsync(home, payment);
        purchase.IsRefund.ShouldBeTrue();
        purchase.Items.ShouldHaveSingleItem().Price.ShouldBe(50m);
    }

    [Test]
    public async Task EachDiscountIsKeptWhereItBelongsAndTheSplitsAddUpAfterIt()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Discounted(home.Year, home.Groceries, home.Transport));

        ReceiptReadingDto reading = (await GetAsync<ReceiptDto>(home, $"receipts/{receipt}")).Reading!;
        ReceiptCheckDto check = await GetAsync<ReceiptCheckDto>(home, $"receipts/{receipt}/check");
        PaymentDto payment = await SaveCheckedAsync(home, receipt, check);
        PurchaseDto purchase = await PurchaseAsync(home, payment);

        ItShouldAnswerWhatWasRead();
        ItShouldShareTheDiscountOverTheSplits();
        ItShouldKeepTheDiscounts();

        void ItShouldAnswerWhatWasRead() => reading.ShouldSatisfyAllConditions(
            r => r.Lines[1].ShouldBe(new ReceiptLineDto("PNP GRND COFFEE 250G", new(89.99m, "ZAR"), new(20m, "ZAR"))),
            r => r.Discounts.ShouldBe([new("Loyalty discount", new(15m, "ZAR"))]),
            r => r.Difference.ShouldBe(0m));

        void ItShouldShareTheDiscountOverTheSplits() => check.ShouldSatisfyAllConditions(
            c => c.Payment.Splits.Select(split => split.Amount).ShouldBe([188.59m, 59.36m]),
            c => c.Discounts.ShouldBe([new("Loyalty discount", new(15m, "ZAR"))]),
            c => c.SharedDiscount.ShouldBe(15m),
            c => c.Difference.ShouldBe(0m),
            c => c.Messages.ShouldBeEmpty());

        void ItShouldKeepTheDiscounts() => purchase.ShouldSatisfyAllConditions(
            p => p.Items[1].ShouldBe(new(2, "PNP GRND COFFEE 250G", "250G", 89.99m, home.Groceries, 20m, 69.99m)),
            p => p.Discounts.ShouldBe([new("Loyalty discount", 15m)]),
            p => p.FullPrice.ShouldBe(282.95m),
            p => p.DiscountOnItems.ShouldBe(20m),
            p => p.DiscountOnWhole.ShouldBe(15m),
            p => p.Difference.ShouldBe(0m));
    }

    [Test]
    public async Task AReceiptThatWasReadBeforeDiscountsWereIsStillCheckedAndSaved()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReceiptReading.Empty with { Merchant = "Pick n Pay" });
        string line = """{ "Description": "Bread", "Amount": { "Amount": 50, "Currency": "ZAR" } }""";
        string old = $$"""
            { "Total": { "Amount": 50, "Currency": "ZAR" }, "Date": "{{home.Year}}-03-14", "Merchant": "Pick n Pay", "IsRefund": false,
              "Lines": [ {{line}} ], "UnreadLines": 0, "SawMoreThanOneTotal": false,
              "Splits": [ { "LineId": "{{home.Groceries}}", "CategoryId": null, "Amount": { "Amount": 50, "Currency": "ZAR" }, "Items": [ {{line}} ] } ] }
            """;
        using (IServiceScope scope = home.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<MenloDbContext>().Database.ExecuteSqlAsync(
                $"UPDATE financial.receipts SET reading = {old}::jsonb WHERE id = {receipt}", Cancellation)).ShouldBe(1);
        }

        ReceiptCheckDto check = await GetAsync<ReceiptCheckDto>(home, $"receipts/{receipt}/check");
        PurchaseDto purchase = await PurchaseAsync(home, await SaveCheckedAsync(home, receipt, check));

        check.Messages.ShouldBeEmpty();
        check.Discounts.ShouldBeEmpty();
        purchase.Items.ShouldBe([new(1, "Bread", null, 50m, home.Groceries, null, 50m)]);
        purchase.Discounts.ShouldBeEmpty();
        purchase.Difference.ShouldBe(0m);
    }

    [Test]
    public async Task ThePurchaseHasTheCorrectedItemsAndDiscounts()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Discounted(home.Year, home.Groceries, home.Transport));
        SaveReceiptRequest corrected = Corrected(
            home,
            [new("Onions 1KG", 25m, null, 1), new("PNP GRND COFFEE 250G", 89.99m, 19.99m, 2), new("Milk 2L", 40m), new(" ", null)],
            [new("Loyalty discount", 10m)]);

        PurchaseDto purchase = await PurchaseAsync(home, await SaveAsync(home, receipt, corrected));

        purchase.Items.ShouldBe(
        [
            new(1, "Onions 1KG", "1KG", 25m, home.Groceries, null, 25m),
            new(2, "PNP GRND COFFEE 250G", "250G", 89.99m, home.Groceries, 19.99m, 70m),
            new(3, "Milk 2L", "2L", 40m, null, null, 40m)
        ]);
        purchase.Discounts.ShouldBe([new("Loyalty discount", 10m)]);
        purchase.Difference.ShouldBe(125m - 80m);
        (await home.PaymentsAsync(home.Groceries)).ShouldHaveSingleItem().Purchase!.Difference.ShouldBe(45m);
    }

    [Test]
    public async Task ItemsThatCantBeKeptAreRefusedAndTheReceiptStays()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, ReadReceipts.Reading(home.Year, 80m, ("Bread", 80m, home.Groceries)));

        HttpResponseMessage refused = await home.Client.PostAsJsonAsync(
            $"/api/budgets/{home.Year}/receipts/{receipt}/payment", Corrected(home, [new("Bread", -1m)], null), Cancellation);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync(Cancellation)).ShouldContain("Receipt.InvalidItems");
        (await home.PaymentsAsync(home.Groceries)).ShouldBeEmpty();
        (await home.Client.GetAsync($"/api/budgets/{home.Year}/receipts/{receipt}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static SaveReceiptRequest Corrected(
        StatementHousehold home, IReadOnlyList<ReceiptItemRequest>? items, IReadOnlyList<ReceiptDiscountRequest>? discounts) => new(
        PaymentKind.ExpensePayment,
        new DateOnly(home.Year, 3, 15),
        80m,
        home.Member,
        "Pick n Pay",
        [new(home.Groceries, null, 50m), new(home.Transport, null, 30m)],
        Items: items,
        Discounts: discounts);

    private static async Task<T> GetAsync<T>(StatementHousehold home, string path) =>
        (await home.Client.GetFromJsonAsync<T>($"/api/budgets/{home.Year}/{path}", Cancellation))!;

    private static Task<PaymentDto> SaveCheckedAsync(StatementHousehold home, Guid receipt, ReceiptCheckDto check) => SaveAsync(
        home,
        receipt,
        Payment(home, check.Payment.Amount!.Value, [.. check.Payment.Splits.Select(split => (split.LineId!.Value, split.Amount))]));

    private static Task<Guid> AddAsync(StatementHousehold home, ReceiptReading reading) =>
        ReadReceipts.AddAsync(home.Services, home.Year, home.Member, reading);

    private static async Task<PaymentDto> SaveBreadAsync(StatementHousehold home, decimal price) => await SaveAsync(
        home,
        await AddAsync(home, ReadReceipts.Reading(home.Year, price, ("Bread 700G", price, home.Groceries))),
        Payment(home, price, (home.Groceries, price)));

    private static Task<PaymentDto> SaveAsync(StatementHousehold home, Guid receipt, object payment) =>
        home.PostAsync<PaymentDto>($"/api/budgets/{home.Year}/receipts/{receipt}/payment", payment);

    // The member corrected the date to the 15th
    private static RecordPaymentRequest Payment(StatementHousehold home, decimal amount, params (Guid Line, decimal Amount)[] splits) => new(
        PaymentKind.ExpensePayment,
        new DateOnly(home.Year, 3, 15),
        amount,
        home.Member,
        "Pick n Pay",
        [.. splits.Select(split => new PaymentSplitRequest(split.Line, null, split.Amount))]);

    private static string PurchaseUrl(StatementHousehold home, Guid payment) => $"/api/budgets/{home.Year}/payments/{payment}/purchase";

    private static async Task<PurchaseDto> PurchaseAsync(StatementHousehold home, PaymentDto payment) =>
        (await home.Client.GetFromJsonAsync<PurchaseDto>(PurchaseUrl(home, payment.Id), Cancellation))!;

    // Menlo refuses to delete a budget with payments on its lines, and so does the database while they have splits. Without
    // the splits, this shows what goes with a budget.
    private static async Task DeleteTheBudgetInTheDatabaseAsync(StatementHousehold home)
    {
        using IServiceScope scope = home.Services.CreateScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        await context.Set<PaymentSplit>()
            .Where(split => context.Payments.Any(payment => payment.Id == split.PaymentId && payment.Date.Year == home.Year))
            .ExecuteDeleteAsync(Cancellation);
        (await context.Budgets.Where(budget => budget.Year == home.Year).ExecuteDeleteAsync(Cancellation)).ShouldBe(1);
    }

    private static async Task<int> PurchasesStoredAsync(StatementHousehold home)
    {
        using IServiceScope scope = home.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MenloDbContext>().Purchases.CountAsync(Cancellation);
    }

    private static async Task<int> ItemsStoredAsync(StatementHousehold home, PaymentDto payment)
    {
        using IServiceScope scope = home.Services.CreateScope();
        PaymentId id = new(payment.Id);
        List<Purchase> stored = await scope.ServiceProvider.GetRequiredService<MenloDbContext>().Purchases.Where(p => p.PaymentId == id).ToListAsync(Cancellation);
        return stored.Sum(purchase => purchase.Items.Count);
    }
}
