using Menlo.Api.Auth;
using Menlo.Api.Purchases;
using Menlo.Api.Ui.Budgets;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The addresses of the pages about what was bought.
/// </summary>
public static class PurchasesUrls
{
    /// <summary>The start of every receipt page's address.</summary>
    public const string Receipts = "/purchases/receipts";

    /// <summary>The query-string value that holds where the page was opened from.</summary>
    public const string ViewKey = "view";

    /// <summary>The address of a receipt as it was saved.</summary>
    /// <param name="purchaseId">The purchase.</param>
    /// <param name="view">The path in Menlo that Close goes back to.</param>
    public static string Receipt(Guid purchaseId, string view) => $"{Receipts}/{purchaseId}?{ViewKey}={Uri.EscapeDataString(view)}";

    /// <summary>
    /// Where Close goes back to: the page it was opened from, or the budget. Anything that isn't a path in Menlo is dropped.
    /// </summary>
    public static string CloseUrl(HttpRequest request) =>
        request.Query[ViewKey].ToString() is var view && LocalUrl.IsLocal(view) && !view.Any(char.IsControl) ? view : BudgetQuery.Path;
}

/// <summary>
/// A receipt as it was saved: the shop, the date, each item and the total.
/// </summary>
/// <param name="Shop">The shop as printed, or "Shop not known".</param>
/// <param name="Date">The date, such as "14 March 2026".</param>
/// <param name="Items">The items, in the order they were printed.</param>
/// <param name="TotalLabel">What the total is: "Total paid", or "Total paid back" for a refund.</param>
/// <param name="Total">The total, such as "R 250.00".</param>
/// <param name="CloseUrl">Where Close goes back to.</param>
public sealed record PurchaseReceiptModel(
    string Shop,
    string Date,
    IReadOnlyList<PurchaseReceiptItemModel> Items,
    string TotalLabel,
    string Total,
    string CloseUrl)
{
    /// <summary>The page for a purchase.</summary>
    public static PurchaseReceiptModel Of(PurchaseDto purchase, string closeUrl) => new(
        purchase.Shop ?? "Shop not known",
        purchase.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
        [
            .. purchase.Items.Select(item => new PurchaseReceiptItemModel(
                item.Text ?? "Text not read",
                item.Size,
                item.Price is { } price ? MoneyFormat.Rand(price) : "Price not read",
                purchase.IsRefund))
        ],
        purchase.IsRefund ? "Total paid back" : "Total paid",
        MoneyFormat.Rand(purchase.Total),
        closeUrl);
}

/// <summary>
/// One item of a receipt.
/// </summary>
/// <param name="Text">The text as printed, or "Text not read".</param>
/// <param name="Size">The size, or null when the text has none.</param>
/// <param name="Price">The price, or "Price not read".</param>
/// <param name="IsReturned">Whether it was returned.</param>
public sealed record PurchaseReceiptItemModel(string Text, string? Size, string Price, bool IsReturned);
