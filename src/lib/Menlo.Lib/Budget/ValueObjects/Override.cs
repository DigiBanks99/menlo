using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// An amount that replaces what a line's plan works out for one month, the current month or a later one. It sits on
/// top of the calculation, so it survives later recalculations, and the calculated amount beneath it is kept. There is
/// at most one for a month.
/// </summary>
public sealed class Override
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal Override(int month, Money amount)
    {
        Month = month;
        Amount = amount;
    }

    /// <summary>
    /// Gets the month, from 1 to 12, it replaces.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the amount the month plans instead of the calculated one.
    /// </summary>
    public Money Amount { get; internal set; }
}
