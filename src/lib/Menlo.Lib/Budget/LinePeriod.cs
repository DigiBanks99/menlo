using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// One month of a line's period: what it planned and had, and how it is judged.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="State">Whether the month is over, still open, or yet to come.</param>
/// <param name="Planned">What the line plans for the month.</param>
/// <param name="Actual">The line's actual for the month, or <see langword="null"/> when there is none.</param>
/// <param name="IsStandIn">Whether <paramref name="Actual"/> is the plan standing in.</param>
/// <param name="Variance">The actual less the plan, or <see langword="null"/> when there is no actual.</param>
/// <param name="Band">The line's judgement band as the month table shows it for that month.</param>
public sealed record LinePeriodMonth(
    int Month,
    BudgetMonthState State,
    decimal Planned,
    decimal? Actual,
    bool IsStandIn,
    decimal? Variance,
    VarianceBand Band);

/// <summary>
/// A line's values over a period of months against its plan. Every figure is read from the month table, so it is the
/// number and band the member sees there.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="LineType">The line's type.</param>
/// <param name="CanBeCut">Whether the line is marked can be cut.</param>
/// <param name="Year">The calendar year.</param>
/// <param name="Months">The months of the period, in order.</param>
public sealed record LinePeriod(
    LineId LineId,
    string Name,
    LineDirection Direction,
    LineType LineType,
    bool CanBeCut,
    int Year,
    IReadOnlyList<LinePeriodMonth> Months)
{
    /// <summary>
    /// Reads a line's planned, actual, variance and band for each month from one month to another.
    /// </summary>
    /// <param name="budget">The budget.</param>
    /// <param name="lineId">The line.</param>
    /// <param name="fromMonth">The first month, from 1 to 12.</param>
    /// <param name="toMonth">The last month, from <paramref name="fromMonth"/> to 12.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <returns>The period, or <see langword="null"/> when the budget has no such line or the months are not a period.</returns>
    public static LinePeriod? Read(
        Budget.Entities.Budget budget,
        LineId lineId,
        int fromMonth,
        int toMonth,
        DateOnly currentMonth,
        Actuals actuals)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(actuals);
        Line? line = budget.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null
            || fromMonth is < 1 or > PlanCalculator.MonthsInYear
            || toMonth < fromMonth
            || toMonth > PlanCalculator.MonthsInYear)
        {
            return null;
        }

        List<LinePeriodMonth> months = [];
        for (int month = fromMonth; month <= toMonth; month++)
        {
            MonthTable table = MonthTable.Build(budget.Year, month, currentMonth, budget.Categories, budget.Lines, actuals);
            MonthTableLine row = table.Lines.First(l => l.LineId == lineId);
            months.Add(new LinePeriodMonth(month, table.State, row.Planned, row.Actual, row.IsStandIn, row.Variance, row.Band));
        }

        return new LinePeriod(line.Id, line.Name, line.Direction, line.LineType, line.CanBeCut, budget.Year, months);
    }
}
