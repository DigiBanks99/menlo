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

    /// <summary>Gets the spelling it follows, or <see langword="null"/> when it was set by hand or found by the searches.</summary>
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
    /// Gives an item the product that both searches put first. No spelling comes of it, so a mistake doesn't spread.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="productId">The product.</param>
    public static ItemMatch Found(PurchasedItemId item, ProductId productId) =>
        new(item.PurchaseId, item.Position, productId, MatchOrigin.Searches, null);

    /// <summary>
    /// Gives an item that was found by the searches the answer of a spelling instead.
    /// </summary>
    /// <param name="spelling">The spelling.</param>
    /// <param name="origin">Whether the spelling was known already, or is a member's answer now.</param>
    public void Follow(Spelling spelling, MatchOrigin origin)
    {
        MustBeFound();
        ProductId = spelling.ProductId;
        Origin = origin;
        SpellingId = spelling.Id;
    }

    /// <summary>
    /// Gives an item that was found by the searches the product that they put first now.
    /// </summary>
    /// <param name="productId">The product.</param>
    public void FindAgain(ProductId productId)
    {
        MustBeFound();
        ProductId = productId;
    }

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

    // Everything else comes from a member's answer
    private void MustBeFound()
    {
        if (Origin != MatchOrigin.Searches)
        {
            throw new InvalidOperationException("Only a match that was found by the searches can be replaced.");
        }
    }
}
