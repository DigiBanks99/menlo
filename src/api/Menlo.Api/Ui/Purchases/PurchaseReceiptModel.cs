using Menlo.Api.Auth;
using Menlo.Api.Purchases;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Ui.Components;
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

    /// <summary>The address of an item's receipt with the item marked. Close goes back to where it was opened from.</summary>
    /// <param name="item">The item.</param>
    /// <param name="view">The path in Menlo that Close goes back to.</param>
    public static string MarkedReceipt(PurchasedItemId item, string view) =>
        string.Create(CultureInfo.InvariantCulture, $"{Receipt(item.PurchaseId.Value, view)}&{ItemKey}={item.Position}#{ItemAnchor(item.Position)}");

    /// <summary>The address of the receipt page that a request was sent from, or <see langword="null"/> when it was another page.</summary>
    public static string? CurrentReceipt(HttpRequest request) =>
        Uri.TryCreate(request.Headers["HX-Current-URL"], UriKind.Absolute, out Uri? page) && page.AbsolutePath.StartsWith($"{Receipts}/", StringComparison.Ordinal)
            ? PathIn(page.PathAndQuery)
            : null;

    /// <summary>A path in Menlo that an address holds, or <see langword="null"/> when it is anything else.</summary>
    public static string? PathIn(string view) => LocalUrl.IsLocal(view) && !view.Any(char.IsControl) ? view : null;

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
        PathIn(request.Query[ViewKey].ToString()) is { } view ? view
        : marked is { } position ? new PurchasesQuery(new PurchasedItemId(new PurchaseId(purchase.Id), position)).Url()
        : BudgetQuery.Path;
}

/// <summary>
/// A receipt as it was saved: the shop, the date, each item, how they come to the total, and the total.
/// </summary>
/// <param name="Shop">The shop as printed, or "Shop not known".</param>
/// <param name="Date">The date, such as "14 March 2026".</param>
/// <param name="Items">The items, in the order they were printed.</param>
/// <param name="Sums">How the items come to the total: the full prices and each kind of discount. Empty when the full prices are
/// the total.</param>
/// <param name="DoesntAddUp">What the page says when the items don't add up, or null when they do.</param>
/// <param name="TotalLabel">What the total is: "Total paid", or "Total paid back" for a refund.</param>
/// <param name="Total">The total, such as "R 250.00".</param>
/// <param name="CloseUrl">Where Close goes back to.</param>
public sealed record PurchaseReceiptModel(
    string Shop,
    string Date,
    IReadOnlyList<PurchaseReceiptItemModel> Items,
    IReadOnlyList<MnlFigure> Sums,
    string? DoesntAddUp,
    string TotalLabel,
    string Total,
    string CloseUrl)
{
    /// <summary>The page for a purchase.</summary>
    /// <param name="purchase">The purchase.</param>
    /// <param name="answers">What its sorted items are, by position.</param>
    /// <param name="marked">The position of the item to mark, or <see langword="null"/>.</param>
    /// <param name="closeUrl">Where Close goes back to.</param>
    /// <param name="canEdit">Whether the member may move an item.</param>
    public static PurchaseReceiptModel Of(PurchaseDto purchase, IReadOnlyDictionary<int, SortedItem> answers, int? marked, string closeUrl, bool canEdit) => new(
        purchase.Shop ?? PurchasesPresentation.NoShop,
        purchase.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
        [
            .. purchase.Items.Select(item => new PurchaseReceiptItemModel(
                PurchasesUrls.ItemAnchor(item.Position),
                answers.TryGetValue(item.Position, out SortedItem? sorted) ? sorted.Answer.Name : item.Text is null ? null : "Not sorted",
                item.Text ?? "Text not read",
                item.Size,
                PriceOf(item),
                SumsOf(item),
                purchase.IsRefund,
                item.Position == marked,
                PurchasesPresentation.IsByMenlo(item.MatchOrigin),
                canEdit && PurchasesPresentation.IsByMenlo(item.MatchOrigin) ? ProductUrls.Move(new PurchasedItemId(new PurchaseId(purchase.Id), item.Position)) : null))
        ],
        SumsOf(purchase),
        PurchasesPresentation.DoesntAddUp(purchase.Difference, purchase.IsRefund),
        purchase.IsRefund ? "Total paid back" : "Total paid",
        MoneyFormat.Rand(purchase.Total),
        closeUrl);

    private static string PriceOf(PurchasedItemDto item) => item.Price is { } price ? MoneyFormat.Rand(price) : "Price not read";

    private static IReadOnlyList<MnlFigure> SumsOf(PurchasedItemDto item) => item.Discount is { } discount
        ?
        [
            new MnlFigure("Full price", PriceOf(item)),
            new MnlFigure("Discount", MoneyFormat.Rand(-discount), MnlTone.Success),
            .. item.Paid is { } paid ? new[] { new MnlFigure("Paid", MoneyFormat.Rand(paid)) } : []
        ]
        : [];

    private static IReadOnlyList<MnlFigure> SumsOf(PurchaseDto purchase)
    {
        MnlFigure[] discounts =
        [
            .. new[] { ("Discounts on items", purchase.DiscountOnItems), ("Discount on the whole receipt", purchase.DiscountOnWhole) }
                .Where(discount => discount.Item2 != 0m)
                .Select(discount => new MnlFigure(discount.Item1, MoneyFormat.Rand(-discount.Item2), MnlTone.Success))
        ];

        return discounts.Length == 0 && purchase.Difference == 0m
            ? []
            : [new MnlFigure("Items at full price", MoneyFormat.Rand(purchase.FullPrice)), .. discounts];
    }
}

/// <summary>
/// One item of a receipt.
/// </summary>
/// <param name="Anchor">The id of its row.</param>
/// <param name="Product">Its product, "Not a product" or "Not sorted", or null when it has no text to sort it by.</param>
/// <param name="Text">The text as printed, or "Text not read".</param>
/// <param name="Size">The size, or null when the text has none.</param>
/// <param name="Price">The full price, or "Price not read".</param>
/// <param name="Sums">Its full price, its discount and what was paid for it, in place of the price. Empty when it has no discount.</param>
/// <param name="IsReturned">Whether it was returned.</param>
/// <param name="IsMarked">Whether it is the item the receipt was opened for.</param>
/// <param name="IsByMenlo">Whether Menlo matched it with its searches.</param>
/// <param name="MoveUrl">Where it can be moved, or null when the member may not or Menlo didn't match it with its searches.</param>
public sealed record PurchaseReceiptItemModel(string Anchor, string? Product, string Text, string? Size, string Price, IReadOnlyList<MnlFigure> Sums, bool IsReturned, bool IsMarked, bool IsByMenlo, string? MoveUrl);
