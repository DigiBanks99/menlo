using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// One line of what was bought, as it was printed. It never changes, and it is recorded only through its
/// <see cref="Purchase"/>.
/// </summary>
public sealed class PurchasedItem
{
    private PurchasedItem(
        PurchaseId purchaseId,
        int position,
        string? text,
        string? size,
        Money? price,
        LineId? lineId,
        Money? discount)
    {
        PurchaseId = purchaseId;
        Position = position;
        Text = text;
        Size = size;
        Price = price;
        LineId = lineId;
        Discount = discount;
    }

    /// <summary>Gets the purchase it belongs to.</summary>
    public PurchaseId PurchaseId { get; }

    /// <summary>Gets its place among the purchase's items, from 1.</summary>
    public int Position { get; }

    /// <summary>Gets the text, its size included, or <see langword="null"/> when it wasn't read.</summary>
    public string? Text { get; }

    /// <summary>Gets the size found in the text, or <see langword="null"/> when it has none.</summary>
    public string? Size { get; }

    /// <summary>Gets the full price, or <see langword="null"/> when it wasn't read. It is positive on a refund too.</summary>
    public Money? Price { get; }

    /// <summary>Gets the budget line it landed on when it was saved, or <see langword="null"/> for none.</summary>
    public LineId? LineId { get; }

    /// <summary>Gets the discount on this item, as a positive amount, or <see langword="null"/> when it has none.</summary>
    public Money? Discount { get; }

    /// <summary>Gets what was paid for it: the full price less the discount. <see langword="null"/> when the price wasn't read.</summary>
    public Money? Paid => Price is { } price ? price with { Amount = price.Amount - (Discount?.Amount ?? 0m) } : null;

    internal static PurchasedItem Of(PurchaseId purchaseId, int position, NewPurchasedItem item)
    {
        string? text = string.IsNullOrWhiteSpace(item.Text) ? null : item.Text.Trim();

        return new PurchasedItem(purchaseId, position, text, ItemSize.In(text), item.Price, item.LineId, item.Discount);
    }
}
