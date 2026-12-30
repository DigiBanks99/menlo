using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Purchases;

/// <summary>
/// One item without a match, as its receipt has it.
/// </summary>
/// <param name="Id">The item.</param>
/// <param name="Shop">The shop as printed, or <see langword="null"/> when it isn't known.</param>
/// <param name="ShopKey">What tells the shop from another, or <see langword="null"/> when it isn't known.</param>
/// <param name="Date">The purchase's date.</param>
/// <param name="KeptAt">When the purchase was saved.</param>
/// <param name="Text">The text.</param>
/// <param name="Size">The size found in the text, or <see langword="null"/>.</param>
/// <param name="Price">The price, or <see langword="null"/> when it wasn't read.</param>
public sealed record UnmatchedItem(
    PurchasedItemId Id,
    string? Shop,
    MerchantKey? ShopKey,
    DateOnly Date,
    DateTimeOffset? KeptAt,
    string Text,
    string? Size,
    Money? Price)
{
    /// <summary>Gets what an answer for it counts for.</summary>
    public SpellingKey Key { get; } = SpellingKey.Of(ShopKey, Text);
}

/// <summary>
/// What a member is asked about once: every unsorted item with the same text at the same shop.
/// </summary>
/// <param name="Key">The text and the shop.</param>
/// <param name="Newest">The item on the newest receipt, which is the one to show.</param>
/// <param name="Items">All of them.</param>
public sealed record UnsortedItem(SpellingKey Key, UnmatchedItem Newest, IReadOnlyList<PurchasedItemId> Items)
{
    /// <summary>
    /// Lists what there is to sort: newest first, and what was put off after all others, the longest ago first.
    /// </summary>
    /// <param name="items">The items without a match.</param>
    /// <param name="putOff">When each text was put off last.</param>
    public static IReadOnlyList<UnsortedItem> ListOf(IEnumerable<UnmatchedItem> items, IReadOnlyDictionary<SpellingKey, DateTimeOffset> putOff) =>
    [
        .. NewestFirst(items)
            .GroupBy(item => item.Key)
            .Select(same => new UnsortedItem(same.Key, same.First(), [.. same.Select(item => item.Id)]))
            .OrderBy(item => putOff.TryGetValue(item.Key, out DateTimeOffset at) ? at : DateTimeOffset.MinValue)
    ];

    // The sorts and the grouping keep the order of what is equal
    private static IEnumerable<UnmatchedItem> NewestFirst(IEnumerable<UnmatchedItem> items) => items
        .OrderByDescending(item => item.Date)
        .ThenByDescending(item => item.KeptAt)
        .ThenBy(item => item.Id.PurchaseId.Value)
        .ThenBy(item => item.Id.Position);
}
