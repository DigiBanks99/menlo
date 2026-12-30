using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// A month that counts.
/// </summary>
/// <param name="Month">The first of the month.</param>
/// <param name="Planned">What was planned.</param>
/// <param name="Amount">What was recorded.</param>
/// <param name="ByMember">The same for each member who recorded something in the year.</param>
internal sealed record CostMonth(DateOnly Month, decimal Planned, decimal Amount, IReadOnlyDictionary<UserId, decimal> ByMember);

/// <summary>
/// What a line, a category or everything cost through the years, up to the end of one of them.
/// </summary>
/// <param name="About">What it is about.</param>
/// <param name="Months">The months that count, in order.</param>
/// <param name="IsSeasonal">Whether the plan has a seasonal variation for it.</param>
internal sealed record CostHistory(InsightSubject About, IReadOnlyList<CostMonth> Months, bool IsSeasonal)
{
    /// <summary>The months of a year.</summary>
    /// <param name="year">The calendar year.</param>
    public IReadOnlyList<CostMonth> In(int year) => [.. Months.Where(month => month.Month.Year == year)];

    /// <summary>The months of a year that also count the year before, each with that one.</summary>
    /// <param name="year">The calendar year.</param>
    public IReadOnlyList<(CostMonth Now, CostMonth Before)> Comparable(int year) =>
    [
        .. In(year).Join(In(year - 1), now => now.Month.Month, before => before.Month.Month, (now, before) => (now, before))
    ];
}
