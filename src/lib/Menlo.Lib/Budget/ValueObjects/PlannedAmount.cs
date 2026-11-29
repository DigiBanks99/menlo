using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// What a line plans for one month of its budget's year. Every commit calculates these from the current month to
/// December and stores them. A month before the current month is never written, so a frozen month keeps what it had.
/// </summary>
public sealed class PlannedAmount
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal PlannedAmount(int month, Money amount)
    {
        Month = month;
        Amount = amount;
    }

    /// <summary>
    /// Gets the month, from 1 to 12.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the amount planned for the month.
    /// </summary>
    public Money Amount { get; internal set; }
}
