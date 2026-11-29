using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// Works out what a line plans for each month. It is a pure function of the plan's layers and the current month, so
/// later layers (overrides, yearly changes, seasonal variations, conditional changes) can add to it without touching
/// who calls it. Today there is one layer: the dated changes that set the baseline.
/// </summary>
public static class PlanCalculator
{
    /// <summary>The currency every planned amount is in.</summary>
    public const string Currency = "ZAR";

    /// <summary>The number of months in a budget year.</summary>
    public const int MonthsInYear = 12;

    /// <summary>
    /// A line's baseline for a month: the amount of the latest dated change that starts at or before it, or R0 when
    /// none has started yet.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static Money BaselineFor(IEnumerable<DatedChange> changes, int month)
    {
        DatedChange? latest = null;
        foreach (DatedChange change in changes)
        {
            if (change.Month <= month && (latest is null || change.Month > latest.Month))
            {
                latest = change;
            }
        }

        return latest?.Amount ?? Money.Zero(Currency);
    }

    /// <summary>
    /// What a line plans for every month that is still open to change, from the current month to December. Months
    /// before the current month are left out: they are frozen and never recalculated. A budget of an earlier year has
    /// no open month, and one of a later year is open from January.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The planned amount for each open month, earliest first.</returns>
    public static IReadOnlyList<(int Month, Money Amount)> Calculate(
        IReadOnlyCollection<DatedChange> changes,
        int year,
        DateOnly currentMonth)
    {
        List<(int Month, Money Amount)> plan = [];
        for (int month = 1; month <= MonthsInYear; month++)
        {
            if (BudgetCalendar.StateOf(year, month, currentMonth) != BudgetMonthState.Frozen)
            {
                plan.Add((month, BaselineFor(changes, month)));
            }
        }

        return plan;
    }
}
