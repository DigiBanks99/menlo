using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// A line followed through the years, up to the end of one of them.
/// </summary>
/// <param name="Line">The line, as that year's budget has it.</param>
/// <param name="FirstId">Its first ID, from the year it was added in.</param>
/// <param name="Months">Every covered month that has no unsorted payments on its category, in order.</param>
internal sealed record LineHistory(HistoryLine Line, LineId FirstId, IReadOnlyList<CostMonth> Months)
{
    /// <summary>
    /// What it cost, from the first month in which something is planned or recorded on it. When nothing is recorded on a
    /// fixed cost the month is left out, because it was most likely paid in another one.
    /// </summary>
    public CostHistory Costs { get; } = new(
        Line,
        [
            .. YearInView.FromTheStart(Months)
                .Where(month => month.Amount != 0m || Line is not { Type: LineType.Fixed, Direction: LineDirection.Expense })
        ],
        Line.IsSeasonal);

    /// <summary>The months of a year, those with nothing recorded too.</summary>
    /// <param name="year">The calendar year.</param>
    public IReadOnlyList<CostMonth> In(int year) => [.. Months.Where(month => month.Month.Year == year)];
}
