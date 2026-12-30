using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// Which item of which purchase. In an address it is the purchase's ID, a dash and the position.
/// </summary>
/// <param name="PurchaseId">The purchase.</param>
/// <param name="Position">The item's place among the purchase's items, from 1.</param>
public readonly record struct PurchasedItemId(PurchaseId PurchaseId, int Position) : IParsable<PurchasedItemId>
{
    /// <inheritdoc />
    public static PurchasedItemId Parse(string s, IFormatProvider? provider) =>
        TryParse(s, provider, out PurchasedItemId id) ? id : throw new FormatException($"'{s}' isn't an item of a purchase.");

    /// <inheritdoc />
    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out PurchasedItemId result)
    {
        result = default;
        if (s?.LastIndexOf('-') is not (> 0 and int dash)
            || !Guid.TryParseExact(s.AsSpan(0, dash), "D", out Guid purchase)
            || !int.TryParse(s.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int position))
        {
            return false;
        }

        result = new PurchasedItemId(new PurchaseId(purchase), position);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{PurchaseId}-{Position}");
}
