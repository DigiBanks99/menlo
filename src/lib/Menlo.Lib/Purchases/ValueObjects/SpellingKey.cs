using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// What an answer counts for: a text at a shop. Receipts whose shop isn't known count as one shop.
/// </summary>
/// <param name="Shop">What tells the shop from another. It is empty when the shop isn't known.</param>
/// <param name="Text">The text without its size.</param>
public sealed record SpellingKey(MerchantKey Shop, SpellingText Text)
{
    /// <summary>Makes the key of an item.</summary>
    /// <param name="shop">The key of the purchase's shop, or <see langword="null"/> when it isn't known.</param>
    /// <param name="text">The item's text, as it was printed.</param>
    public static SpellingKey Of(MerchantKey? shop, string text) => new(shop ?? MerchantKey.Of(string.Empty), SpellingText.Of(text));
}
