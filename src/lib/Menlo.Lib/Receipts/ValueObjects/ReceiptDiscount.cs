using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Receipts.ValueObjects;

/// <summary>
/// A discount on the whole receipt, not on one of its items.
/// </summary>
/// <param name="Text">What the receipt calls it, or <see langword="null"/> when that wasn't read.</param>
/// <param name="Amount">How much was taken off, as a positive amount.</param>
public sealed record ReceiptDiscount(string? Text, Money Amount)
{
    private const int CentsInARand = 100;

    /// <summary>
    /// Shares an amount over splits in proportion to what each holds, to the cent. Each share is rounded down, and the cents
    /// left over go to the largest split, or to the first of the largest.
    /// </summary>
    /// <param name="amount">The amount to share.</param>
    /// <param name="splits">What each split holds.</param>
    /// <returns>
    /// Each split's share, in the same order. They are all 0 when there is nothing to share, or the amount is more than the
    /// splits hold together.
    /// </returns>
    public static IReadOnlyList<decimal> Share(decimal amount, IReadOnlyList<decimal> splits)
    {
        decimal[] shares = new decimal[splits.Count];
        decimal together = splits.Sum();
        if (amount <= 0m || amount > together)
        {
            return shares;
        }

        int largest = 0;
        for (int index = 0; index < splits.Count; index++)
        {
            shares[index] = Math.Floor(splits[index] * amount * CentsInARand / together) / CentsInARand;
            largest = splits[index] > splits[largest] ? index : largest;
        }

        shares[largest] += amount - shares.Sum();
        return shares;
    }
}
