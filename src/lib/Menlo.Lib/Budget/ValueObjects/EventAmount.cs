using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// What an event line plans in one month. An event line has amounts only in the months chosen for it, so every other
/// month plans R0. The amount is absolute, not a change to a baseline: event lines have no baseline. There is at most
/// one for a month.
/// </summary>
public sealed class EventAmount
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal EventAmount(int month, Money amount)
    {
        Month = month;
        Amount = amount;
    }

    /// <summary>
    /// Gets the month, from 1 to 12, the amount is planned in.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the amount the month plans.
    /// </summary>
    public Money Amount { get; internal set; }
}
