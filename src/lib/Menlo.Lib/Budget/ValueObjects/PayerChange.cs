using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// One payer's share of a line from a month of the budget's year onwards. A month's payers are those of the latest
/// month, at or before it, that has a change: all the payers of that change together are the line's split from then
/// until a later change replaces it. Before a line's first change, its own payers pay.
/// </summary>
public sealed class PayerChange
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal PayerChange(int fromMonth, UserId userId, int percent)
    {
        FromMonth = fromMonth;
        UserId = userId;
        Percent = percent;
    }

    /// <summary>
    /// Gets the month, from 1 to 12, the split starts in.
    /// </summary>
    public int FromMonth { get; }

    /// <summary>
    /// Gets the member who pays.
    /// </summary>
    public UserId UserId { get; }

    /// <summary>
    /// Gets the share they pay, a whole percentage from 1 to 100.
    /// </summary>
    public int Percent { get; }
}
