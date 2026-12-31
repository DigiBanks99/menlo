using Menlo.Api.Budget;
using Menlo.Api.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Lib.Budget.Entities;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Purchases;

/// <summary>
/// Saves receipts as payments, so there are purchased items to sort.
/// </summary>
internal static class Shopping
{
    /// <summary>Saves a receipt of R50 at a shop on a day in March, and gives the purchase's ID.</summary>
    public static Task<Guid> BuyAsync(this StatementHousehold home, int day, string? shop, params (string? Text, decimal? Price)[] items) =>
        home.PayAsync(PaymentKind.ExpensePayment, day, shop, items);

    /// <summary>Saves a refund of R50 at a shop on a day in March, and gives the purchase's ID.</summary>
    public static Task<Guid> ReturnAsync(this StatementHousehold home, int day, string? shop, params (string? Text, decimal? Price)[] items) =>
        home.PayAsync(PaymentKind.Refund, day, shop, items);

    private static async Task<Guid> PayAsync(this StatementHousehold home, PaymentKind kind, int day, string? shop, (string? Text, decimal? Price)[] items)
    {
        Guid receipt = await ReadReceipts.AddAsync(
            home.Services,
            home.Year,
            home.Member,
            ReadReceipts.Reading(home.Year, 50m, [.. items.Select(item => (item.Text, item.Price, (Guid?)home.Groceries))]) with { Merchant = shop });
        PaymentDto payment = await home.PostAsync<PaymentDto>(
            $"/api/budgets/{home.Year}/receipts/{receipt}/payment",
            new RecordPaymentRequest(kind, new DateOnly(home.Year, 3, day), 50m, home.Member, null, [new(home.Groceries, null, 50m)], SaveAnyway: true));

        return (await home.Client.GetFromJsonAsync<PurchaseDto>(
            $"/api/budgets/{home.Year}/payments/{payment.Id}/purchase", TestContext.Current!.Execution.CancellationToken))!.Id;
    }
}
