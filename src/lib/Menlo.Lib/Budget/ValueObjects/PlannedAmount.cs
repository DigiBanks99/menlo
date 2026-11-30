using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// What a line plans for one month of its budget's year. Every commit calculates these from the current month to
/// December and stores them. A month before the current month is never written, so a frozen month keeps what it had.
/// When the month is overridden, the amount is the override's and the calculated amount beneath it is kept.
/// </summary>
public sealed class PlannedAmount
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal PlannedAmount(int month, Money amount, Money calculatedAmount)
    {
        Month = month;
        Amount = amount;
        CalculatedAmount = calculatedAmount;
    }

    /// <summary>
    /// Gets the month, from 1 to 12.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the amount planned for the month: the override's when the month is overridden, otherwise the calculated
    /// amount.
    /// </summary>
    public Money Amount { get; internal set; }

    /// <summary>
    /// Gets what the plan's layers work out for the month, beneath any override. Without an override it is the same as
    /// <see cref="Amount"/>.
    /// </summary>
    public Money CalculatedAmount { get; internal set; }
}
