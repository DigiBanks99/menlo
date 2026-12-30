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
    private PurchasedItem(PurchaseId purchaseId, int position, string? text, string? size, Money? price, LineId? lineId)
    {
        PurchaseId = purchaseId;
        Position = position;
        Text = text;
        Size = size;
        Price = price;
        LineId = lineId;
    }

    /// <summary>Gets the purchase it belongs to.</summary>
    public PurchaseId PurchaseId { get; }

    /// <summary>Gets its place among the purchase's items, from 1.</summary>
    public int Position { get; }

    /// <summary>Gets the text, its size included, or <see langword="null"/> when it wasn't read.</summary>
    public string? Text { get; }

    /// <summary>Gets the size found in the text, or <see langword="null"/> when it has none.</summary>
    public string? Size { get; }

    /// <summary>Gets the price, or <see langword="null"/> when it wasn't read. It is positive on a refund too.</summary>
    public Money? Price { get; }

    /// <summary>Gets the budget line it landed on when it was saved, or <see langword="null"/> for none.</summary>
    public LineId? LineId { get; }

    internal static PurchasedItem Of(PurchaseId purchaseId, int position, NewPurchasedItem item)
    {
        string? text = string.IsNullOrWhiteSpace(item.Text) ? null : item.Text.Trim();

        return new PurchasedItem(purchaseId, position, text, ItemSize.In(text), item.Price, item.LineId);
    }
}
