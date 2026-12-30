using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// A text at a shop that a member doesn't want to sort now. It comes after all others, for everyone.
/// </summary>
public sealed class PutOffText
{
    private PutOffText(MerchantKey shopKey, SpellingText text, DateTimeOffset putOffAt)
    {
        ShopKey = shopKey;
        Text = text;
        PutOffAt = putOffAt;
    }

    /// <summary>Gets what tells the shop from another. It is empty when the shop isn't known.</summary>
    public MerchantKey ShopKey { get; }

    /// <summary>Gets the text without its size.</summary>
    public SpellingText Text { get; }

    /// <summary>Gets when it was put off last.</summary>
    public DateTimeOffset PutOffAt { get; private set; }

    /// <summary>
    /// Puts a text off.
    /// </summary>
    /// <param name="key">The text and the shop.</param>
    /// <param name="now">The time.</param>
    public static PutOffText Of(SpellingKey key, DateTimeOffset now) => new(key.Shop, key.Text, now);

    /// <summary>
    /// Puts it off again, behind what was put off since.
    /// </summary>
    /// <param name="now">The time.</param>
    public void PutOffAgain(DateTimeOffset now) => PutOffAt = now;
}
