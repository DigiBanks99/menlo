using Menlo.Api.Auth;
using Menlo.Api.Purchases;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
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

    /// <summary>The query-string value that holds the position of the item to mark.</summary>
    public const string ItemKey = "item";

    /// <summary>The address of an item's receipt with the item marked. Close goes back to the item on the Purchases page.</summary>
    /// <param name="item">The item.</param>
    public static string MarkedReceipt(PurchasedItemId item) =>
        string.Create(CultureInfo.InvariantCulture, $"{Receipts}/{item.PurchaseId}?{ItemKey}={item.Position}#{ItemAnchor(item.Position)}");

    /// <summary>The id of an item's row on its receipt.</summary>
    public static string ItemAnchor(int position) => string.Create(CultureInfo.InvariantCulture, $"receipt-item-{position}");

    /// <summary>The position of the item to mark, or <see langword="null"/> when the purchase has no such item.</summary>
    public static int? PositionIn(PurchaseDto purchase, string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int position) && purchase.Items.Any(item => item.Position == position)
            ? position
            : null;

    /// <summary>
    /// Where Close goes back to: the page it was opened from, the marked item on the Purchases page, or the budget. Anything
    /// that isn't a path in Menlo is dropped.
    /// </summary>
    public static string CloseUrl(HttpRequest request, PurchaseDto purchase, int? marked) =>
        request.Query[ViewKey].ToString() is var view && LocalUrl.IsLocal(view) && !view.Any(char.IsControl) ? view
        : marked is { } position ? new PurchasesQuery(new PurchasedItemId(new PurchaseId(purchase.Id), position)).Url()
        : BudgetQuery.Path;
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
    /// <param name="purchase">The purchase.</param>
    /// <param name="answers">What its sorted items are, by position.</param>
    /// <param name="marked">The position of the item to mark, or <see langword="null"/>.</param>
    /// <param name="closeUrl">Where Close goes back to.</param>
    public static PurchaseReceiptModel Of(PurchaseDto purchase, IReadOnlyDictionary<int, ItemAnswer> answers, int? marked, string closeUrl) => new(
        purchase.Shop ?? PurchasesPresentation.NoShop,
        purchase.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
        [
            .. purchase.Items.Select(item => new PurchaseReceiptItemModel(
                PurchasesUrls.ItemAnchor(item.Position),
                answers.TryGetValue(item.Position, out ItemAnswer answer) ? answer.Name : item.Text is null ? null : "Not sorted",
                item.Text ?? "Text not read",
                item.Size,
                item.Price is { } price ? MoneyFormat.Rand(price) : "Price not read",
                purchase.IsRefund,
                item.Position == marked))
        ],
        purchase.IsRefund ? "Total paid back" : "Total paid",
        MoneyFormat.Rand(purchase.Total),
        closeUrl);
}

/// <summary>
/// One item of a receipt.
/// </summary>
/// <param name="Anchor">The id of its row.</param>
/// <param name="Product">Its product, "Not a product" or "Not sorted", or null when it has no text to sort it by.</param>
/// <param name="Text">The text as printed, or "Text not read".</param>
/// <param name="Size">The size, or null when the text has none.</param>
/// <param name="Price">The price, or "Price not read".</param>
/// <param name="IsReturned">Whether it was returned.</param>
/// <param name="IsMarked">Whether it is the item the receipt was opened for.</param>
public sealed record PurchaseReceiptItemModel(string Anchor, string? Product, string Text, string? Size, string Price, bool IsReturned, bool IsMarked);
