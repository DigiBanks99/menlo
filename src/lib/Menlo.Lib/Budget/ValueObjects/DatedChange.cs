using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A line's baseline amount from a month of its budget's year onwards: the first layer of the plan. A month's baseline
/// is the latest dated change that starts at or before it, so a change stands until a later one replaces it. A line
/// ends with a dated change to R0.
/// </summary>
public sealed class DatedChange
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal DatedChange(int month, Money amount)
    {
        Month = month;
        Amount = amount;
    }

    /// <summary>
    /// Gets the month, from 1 to 12, the amount starts in.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the baseline amount from <see cref="Month"/> onwards.
    /// </summary>
    public Money Amount { get; internal set; }
}
