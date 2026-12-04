using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// One payment split as the actuals read sees it: what kind of payment it is on, the month it was paid, where it is
/// and how much.
/// </summary>
/// <param name="Kind">The kind of the split's payment.</param>
/// <param name="Month">The month of the payment's date, from 1 to 12.</param>
/// <param name="LineId">The line the split is on, or <see langword="null"/> for an unsorted split.</param>
/// <param name="CategoryId">The lowest-level category an unsorted split is on, or <see langword="null"/> for a split on
/// a line.</param>
/// <param name="Amount">The split's amount in rand, above or equal to R0 as it was recorded.</param>
public sealed record ActualSplit(PaymentKind Kind, int Month, LineId? LineId, CategoryId? CategoryId, decimal Amount);

/// <summary>
/// What a budget year's payments add up to: for a line and month, the sum of the splits on it; for a category and
/// month, the sum of its unsorted splits. A refund counts against the actual it is on. A line or category with no split
/// in a month has no actual, which is not the same as an actual of R0 (a split of R0 is Nothing this month).
/// </summary>
public sealed class Actuals
{
    private readonly Dictionary<(LineId Line, int Month), decimal> _lines = [];
    private readonly Dictionary<(CategoryId Category, int Month), decimal> _unsorted = [];

    private Actuals()
    {
    }

    /// <summary>Gets nothing recorded anywhere.</summary>
    public static Actuals None { get; } = new();

    /// <summary>
    /// Adds up a year's payment splits.
    /// </summary>
    /// <param name="splits">The splits of the year's payments.</param>
    public static Actuals From(IEnumerable<ActualSplit> splits)
    {
        Actuals actuals = new();
        foreach (ActualSplit split in splits)
        {
            decimal amount = Signed(split.Kind, split.Amount);
            if (split.LineId is { } line)
            {
                actuals._lines[(line, split.Month)] = actuals._lines.GetValueOrDefault((line, split.Month)) + amount;
            }
            else if (split.CategoryId is { } category)
            {
                actuals._unsorted[(category, split.Month)] = actuals._unsorted.GetValueOrDefault((category, split.Month)) + amount;
            }
        }

        return actuals;
    }

    /// <summary>
    /// Gets what a line has recorded in a month.
    /// </summary>
    /// <returns>The sum of the line's splits, or <see langword="null"/> when none is recorded that month.</returns>
    public decimal? ForLine(LineId line, int month) =>
        _lines.TryGetValue((line, month), out decimal amount) ? amount : null;

    /// <summary>
    /// Gets what is unsorted on a category in a month.
    /// </summary>
    /// <returns>The sum of the category's unsorted splits, or <see langword="null"/> when it has none that month.</returns>
    public decimal? UnsortedFor(CategoryId category, int month) =>
        _unsorted.TryGetValue((category, month), out decimal amount) ? amount : null;

    // A refund pays money back to the household, so it lowers the actual it is on
    private static decimal Signed(PaymentKind kind, decimal amount) => kind == PaymentKind.Refund ? -amount : amount;
}
