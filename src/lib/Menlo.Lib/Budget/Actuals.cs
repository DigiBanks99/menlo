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
/// A line's actual in a month once stand-ins are applied.
/// </summary>
/// <param name="Amount">The sum of the line's splits, or its planned amount when it stands in.</param>
/// <param name="IsStandIn">Whether the plan stands in because nothing is recorded.</param>
public readonly record struct LineActual(decimal Amount, bool IsStandIn);

/// <summary>
/// What a budget year's payments add up to: for a line and month, the sum of the splits on it; for a category and
/// month, the sum of its unsorted splits. A refund counts against the actual it is on. A line or category with no split
/// in a month has no actual, which is not the same as an actual of R0 (a split of R0 is Nothing this month).
/// </summary>
public sealed class Actuals
{
    private readonly Dictionary<(LineId Line, int Month), decimal> _lines = [];
    private readonly Dictionary<(CategoryId Category, int Month), decimal> _unsorted = [];

    private readonly Dictionary<(CategoryId Category, int Month), decimal> _unsortedIncome = [];
    private readonly HashSet<(LineId Line, int Month)> _nothing = [];
    private readonly HashSet<int> _paid = [];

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
            if (split.Amount != 0m)
            {
                actuals._paid.Add(split.Month);
            }

            if (split.LineId is { } line)
            {
                actuals._lines[(line, split.Month)] = actuals._lines.GetValueOrDefault((line, split.Month)) + amount;

                // Only Nothing this month records R0, so the mark is read from the split: a payment and its full refund
                // also add up to R0
                if (split.Amount == 0m)
                {
                    actuals._nothing.Add((line, split.Month));
                }
            }
            else if (split.CategoryId is { } category)
            {
                actuals._unsorted[(category, split.Month)] = actuals._unsorted.GetValueOrDefault((category, split.Month)) + amount;
                if (split.Kind == PaymentKind.IncomePayment)
                {
                    actuals._unsortedIncome[(category, split.Month)] = actuals._unsortedIncome.GetValueOrDefault((category, split.Month)) + amount;
                }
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
    /// Gets whether anything was paid or received in a month. Nothing this month doesn't count.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    public bool HasPayments(int month) => _paid.Contains(month);

    /// <summary>
    /// Gets whether a line is marked Nothing this month in a month, even when a payment was added to it later.
    /// </summary>
    public bool IsNothingThisMonth(LineId line, int month) => _nothing.Contains((line, month));

    /// <summary>
    /// Gets a line's actual in a month: what is recorded on it, or else its planned amount standing in. A captured R0
    /// counts as recorded, so it doesn't stand in. An unsorted split on the line's category that month turns the
    /// stand-in off, so a line with nothing recorded has no actual until the split is sorted.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="category">The lowest-level category the line is in.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="planned">What the line plans for the month.</param>
    /// <returns>The line's actual, or <see langword="null"/> when nothing is recorded and no stand-in applies.</returns>
    public LineActual? ActualFor(LineId line, CategoryId category, int month, decimal planned)
    {
        if (ForLine(line, month) is { } recorded)
        {
            return new LineActual(recorded, IsStandIn: false);
        }

        return UnsortedFor(category, month) is null ? new LineActual(planned, IsStandIn: true) : null;
    }

    /// <summary>
    /// Gets the unsorted income across every category in a month.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    public decimal UnsortedIncomeTotal(int month) => _unsortedIncome.Where(entry => entry.Key.Month == month).Sum(entry => entry.Value);

    /// <summary>
    /// Gets the unsorted expenses across every category in a month, less refunds.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    public decimal UnsortedExpensesTotal(int month) =>
        _unsorted.Where(entry => entry.Key.Month == month).Sum(entry => entry.Value) - UnsortedIncomeTotal(month);

    /// <summary>
    /// Gets what is unsorted on a category in a month, income and expenses added together.
    /// </summary>
    /// <returns>The sum of the category's unsorted splits, or <see langword="null"/> when it has none that month.</returns>
    public decimal? UnsortedFor(CategoryId category, int month) =>
        _unsorted.TryGetValue((category, month), out decimal amount) ? amount : null;

    /// <summary>
    /// Gets how much of what <see cref="UnsortedFor"/> gives for a category in a month was paid to the household.
    /// </summary>
    /// <returns>The sum of the category's unsorted income splits, R0 when it has none that month.</returns>
    public decimal UnsortedIncomeFor(CategoryId category, int month) => _unsortedIncome.GetValueOrDefault((category, month));

    /// <summary>
    /// Gets how much of what <see cref="UnsortedFor"/> gives for a category in a month was spent.
    /// </summary>
    /// <returns>The sum of the category's unsorted expense splits less its refunds, R0 when it has none that month.</returns>
    public decimal UnsortedExpensesFor(CategoryId category, int month) =>
        (UnsortedFor(category, month) ?? 0m) - UnsortedIncomeFor(category, month);

    /// <summary>
    /// Gets the categories with an unsorted split in the year.
    /// </summary>
    public IReadOnlySet<CategoryId> UnsortedCategories => _unsorted.Keys.Select(key => key.Category).ToHashSet();

    // A refund pays money back to the household, so it lowers the actual it is on
    private static decimal Signed(PaymentKind kind, decimal amount) => kind == PaymentKind.Refund ? -amount : amount;
}
