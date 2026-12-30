using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// What one item is: a product, or not a product. It is kept apart from the item, which never changes. An item without one
/// is unsorted.
/// </summary>
public sealed class ItemMatch
{
    private ItemMatch(PurchaseId purchaseId, int position, ProductId? productId, MatchOrigin origin, SpellingId? spellingId)
    {
        PurchaseId = purchaseId;
        Position = position;
        ProductId = productId;
        Origin = origin;
        SpellingId = spellingId;
    }

    /// <summary>Gets the purchase the item belongs to.</summary>
    public PurchaseId PurchaseId { get; }

    /// <summary>Gets the item's place among the purchase's items, from 1.</summary>
    public int Position { get; }

    /// <summary>Gets the product, or <see langword="null"/> when the item isn't one.</summary>
    public ProductId? ProductId { get; }

    /// <summary>Gets where it comes from.</summary>
    public MatchOrigin Origin { get; }

    /// <summary>Gets the spelling it follows, or <see langword="null"/> when it was set by hand.</summary>
    public SpellingId? SpellingId { get; }

    /// <summary>
    /// Gives an item the answer of a spelling.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="spelling">The spelling.</param>
    /// <param name="origin">Whether the spelling was known already, or is a member's answer now.</param>
    public static ItemMatch Of(PurchasedItemId item, Spelling spelling, MatchOrigin origin) =>
        new(item.PurchaseId, item.Position, spelling.ProductId, origin, spelling.Id);
}
