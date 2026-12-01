using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// Works out what a line plans for each month. It is a pure function of the plan's layers and the current month, so
/// later layers (overrides, yearly changes, seasonal variations, conditional changes) can add to it without touching
/// who calls it. Today there are four layers: the dated changes that set the baseline, the yearly changes that raise
/// or lower it from a month, the conditional changes that do the same from a trigger's month, and overrides that
/// replace one month on top of them.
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
    /// A line's baseline for a month with its yearly changes on top: the dated baseline, then every yearly change that
    /// has started by the month, in the order of the months they start in.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="yearlyChanges">The line's yearly changes, in any order.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static Money BaselineFor(
        IEnumerable<DatedChange> changes,
        IEnumerable<YearlyChange> yearlyChanges,
        int month)
    {
        Money baseline = BaselineFor(changes, month);
        foreach (YearlyChange yearly in yearlyChanges.Where(y => y.FromMonth <= month).OrderBy(y => y.FromMonth))
        {
            baseline = yearly.Apply(baseline);
        }

        return baseline;
    }

    /// <summary>
    /// A line's baseline for a month with its yearly changes and its conditional changes on top: the dated baseline,
    /// then every yearly change that has started by the month, then every conditional change whose trigger's month is
    /// at or before it, in the order of those months.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="yearlyChanges">The line's yearly changes, in any order.</param>
    /// <param name="conditionalChanges">The line's conditional changes, in any order.</param>
    /// <param name="triggerMonths">The month each trigger is expected in. A conditional change whose trigger isn't in
    /// it doesn't apply.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static Money BaselineFor(
        IEnumerable<DatedChange> changes,
        IEnumerable<YearlyChange> yearlyChanges,
        IReadOnlyCollection<ConditionalChange> conditionalChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        int month) =>
        WithConditionalChanges(BaselineFor(changes, yearlyChanges, month), conditionalChanges, triggerMonths, month);

    /// <summary>
    /// Which layers shape what a line plans for a month, lowest first. An event line has no baseline, so it reports
    /// only its event amount and any override; any other line reports its baseline once a dated change has started,
    /// the yearly changes and conditional changes that have started, and any override.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="yearlyChanges">The line's yearly changes, in any order.</param>
    /// <param name="conditionalChanges">The line's conditional changes, in any order.</param>
    /// <param name="triggerMonths">The month each trigger is expected in. A conditional change whose trigger isn't in
    /// it doesn't apply.</param>
    /// <param name="overrides">The line's overrides, in any order.</param>
    /// <param name="eventAmounts">An event line's amounts; <see langword="null"/> for a line that isn't an event line.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static IReadOnlyList<PlanLayer> LayersFor(
        IReadOnlyCollection<DatedChange> changes,
        IReadOnlyCollection<YearlyChange> yearlyChanges,
        IReadOnlyCollection<ConditionalChange> conditionalChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        IReadOnlyCollection<Override> overrides,
        IReadOnlyCollection<EventAmount>? eventAmounts,
        int month)
    {
        List<PlanLayer> layers = [];
        if (eventAmounts is null)
        {
            if (changes.Any(c => c.Month <= month))
            {
                layers.Add(PlanLayer.Baseline);
            }

            if (yearlyChanges.Any(y => y.FromMonth <= month))
            {
                layers.Add(PlanLayer.YearlyChange);
            }

            if (conditionalChanges.Any(c => triggerMonths.TryGetValue(c.TriggerId, out int from) && from <= month))
            {
                layers.Add(PlanLayer.ConditionalChange);
            }
        }
        else if (eventAmounts.Any(e => e.Month == month))
        {
            layers.Add(PlanLayer.Event);
        }

        if (overrides.Any(o => o.Month == month))
        {
            layers.Add(PlanLayer.Override);
        }

        return layers;
    }

    /// <summary>
    /// A baseline with the conditional changes on top that have started by the month: those whose trigger's month is at
    /// or before it, in the order of those months.
    /// </summary>
    private static Money WithConditionalChanges(
        Money baseline,
        IReadOnlyCollection<ConditionalChange> conditionalChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        int month)
    {
        foreach (ConditionalChange change in conditionalChanges
                     .Where(c => triggerMonths.TryGetValue(c.TriggerId, out int from) && from <= month)
                     .OrderBy(c => triggerMonths[c.TriggerId]))
        {
            baseline = change.Apply(baseline);
        }

        return baseline;
    }

    /// <summary>
    /// What a line plans for every month that is still open to change, from the current month to December. Months
    /// before the current month are left out: they are frozen and never recalculated. A budget of an earlier year has
    /// no open month, and one of a later year is open from January. An override replaces a month's amount, and the
    /// calculated amount beneath it is kept. An event line has no baseline: it plans its event amount in the months
    /// chosen for it and R0 in every other month.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="yearlyChanges">The line's yearly changes, in any order.</param>
    /// <param name="overrides">The line's overrides, at most one for a month, in any order.</param>
    /// <param name="conditionalChanges">The line's conditional changes, in any order.</param>
    /// <param name="triggerMonths">The month each trigger is expected in. A conditional change whose trigger isn't in
    /// it doesn't apply.</param>
    /// <param name="eventAmounts">An event line's amounts, at most one for a month, in any order; <see langword="null"/>
    /// for a line that isn't an event line, which plans its baseline.</param>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What each open month plans, earliest first.</returns>
    public static IReadOnlyList<PlannedMonth> Calculate(
        IReadOnlyCollection<DatedChange> changes,
        IReadOnlyCollection<YearlyChange> yearlyChanges,
        IReadOnlyCollection<ConditionalChange> conditionalChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        IReadOnlyCollection<Override> overrides,
        IReadOnlyCollection<EventAmount>? eventAmounts,
        int year,
        DateOnly currentMonth)
    {
        List<PlannedMonth> plan = [];
        for (int month = 1; month <= MonthsInYear; month++)
        {
            if (BudgetCalendar.StateOf(year, month, currentMonth) == BudgetMonthState.Frozen)
            {
                continue;
            }

            Money calculated = eventAmounts is null
                ? BaselineFor(changes, yearlyChanges, conditionalChanges, triggerMonths, month)
                : eventAmounts.FirstOrDefault(e => e.Month == month)?.Amount ?? Money.Zero(Currency);
            Override? overridden = overrides.FirstOrDefault(o => o.Month == month);
            plan.Add(new PlannedMonth(month, overridden?.Amount ?? calculated, calculated));
        }

        return plan;
    }
}

/// <summary>
/// A layer that shapes what a line plans for a month.
/// </summary>
public enum PlanLayer
{
    /// <summary>The dated changes a commit wrote: the line's baseline.</summary>
    Baseline,

    /// <summary>A yearly change that raised or lowered the baseline.</summary>
    YearlyChange,

    /// <summary>A conditional change whose trigger's month has come.</summary>
    ConditionalChange,

    /// <summary>An event line's amount for the month.</summary>
    Event,

    /// <summary>An override that replaces the calculated amount.</summary>
    Override
}

/// <summary>
/// What a line plans for one month.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Amount">The amount planned: the override's when the month is overridden.</param>
/// <param name="CalculatedAmount">What the layers beneath any override work out.</param>
public sealed record PlannedMonth(int Month, Money Amount, Money CalculatedAmount);
