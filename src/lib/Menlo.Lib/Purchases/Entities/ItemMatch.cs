using CSharpFunctionalExtensions;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.Errors;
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
    public ProductId? ProductId { get; private set; }

    /// <summary>Gets where it comes from.</summary>
    public MatchOrigin Origin { get; private set; }

    /// <summary>Gets the spelling it follows, or <see langword="null"/> when it was set by hand.</summary>
    public SpellingId? SpellingId { get; private set; }

    /// <summary>
    /// Gives an item the answer of a spelling.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="spelling">The spelling.</param>
    /// <param name="origin">Whether the spelling was known already, or is a member's answer now.</param>
    public static ItemMatch Of(PurchasedItemId item, Spelling spelling, MatchOrigin origin) =>
        new(item.PurchaseId, item.Position, spelling.ProductId, origin, spelling.Id);

    /// <summary>
    /// Sets what only this item is. It follows no spelling.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="productId">The product, or <see langword="null"/> when the item isn't one.</param>
    public static ItemMatch ByHand(PurchasedItemId item, ProductId? productId) =>
        new(item.PurchaseId, item.Position, productId, MatchOrigin.ByHand, spellingId: null);

    /// <summary>
    /// Moves only this item. It doesn't follow its spelling any more, so moving that leaves it where it is.
    /// </summary>
    /// <param name="productId">The product, or <see langword="null"/> when the item isn't one.</param>
    /// <returns>Success, or that it is there already.</returns>
    public UnitResult<PurchaseError> MoveByHand(ProductId? productId)
    {
        if (productId == ProductId)
        {
            return new AlreadyThereError();
        }

        ProductId = productId;
        Origin = MatchOrigin.ByHand;
        SpellingId = null;

        return UnitResult.Success<PurchaseError>();
    }

    /// <summary>Takes the item along to another product. Where its match comes from stays the same.</summary>
    /// <param name="productId">The product.</param>
    internal void GoAlongTo(ProductId productId) => ProductId = productId;
}
