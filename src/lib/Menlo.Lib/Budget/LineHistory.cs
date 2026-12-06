using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// One month of a line's year: what it planned and what was recorded on it.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Planned">What the line planned for the month, R0 when the line has no plan for it.</param>
/// <param name="Actual">What payments recorded on the line that month add up to (refunds counted against it), or
/// <see langword="null"/> when none is recorded. The plan never stands in for it.</param>
public sealed record LineMonth(int Month, Money Planned, Money? Actual);

/// <summary>
/// One year of a line's history: the line as that year's budget has it, with its twelve months.
/// </summary>
/// <param name="Year">The budget year.</param>
/// <param name="LineId">The line in that year's budget.</param>
/// <param name="Name">The line's name that year.</param>
/// <param name="Months">The twelve months, January first.</param>
public sealed record LineYear(int Year, LineId LineId, string Name, IReadOnlyList<LineMonth> Months)
{
    /// <summary>
    /// Reads a line's year from its budget year's plan and actuals.
    /// </summary>
    /// <param name="year">The budget's year.</param>
    /// <param name="line">The line.</param>
    /// <param name="actuals">What the budget year's payments add up to.</param>
    public static LineYear Of(int year, Line line, Actuals actuals) => new(
        year,
        line.Id,
        line.Name,
        [.. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => new LineMonth(
            month,
            line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount ?? Money.Zero(PlanCalculator.Currency),
            actuals.ForLine(line.Id, month) is { } recorded ? Money.Create(recorded, PlanCalculator.Currency).Value : null))]);
}

/// <summary>
/// A line followed back across years through the line each year's copy came from. The chain ends at a line with no
/// earlier line: one that was never copied, or whose original was removed since (a line removed and added again starts
/// a new chain).
/// </summary>
/// <param name="Years">The line's years, the line asked about first and the earliest year last.</param>
public sealed record LineHistory(IReadOnlyList<LineYear> Years)
{
    /// <summary>
    /// Gets the years before the line asked about, nearest first.
    /// </summary>
    public IEnumerable<LineYear> PreviousYears => Years.Skip(1);
}
