using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// Works out what a line plans for each month. It is a pure function of the plan's layers and the current month, so
/// later layers can add to it without touching who calls it. Today there are five layers, lowest first: the dated
/// changes that set the baseline, the yearly changes that raise or lower it from a month, the conditional changes that
/// do the same from a trigger's month, the seasonal variations that do it in chosen months only, and overrides that
/// replace one month on top of them (ADR-008).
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
    /// A line's amount for a month with every layer beneath an override: the dated baseline, the yearly changes that
    /// have started, the conditional changes whose trigger's month has come, and then the seasonal variations that
    /// shape the month. A variation is relative, so it moves with everything beneath it, and in a month it doesn't
    /// shape the amount is what it would be without it. Variations stack by their first month, a percentage before an
    /// amount when those tie, so the result never depends on the order they were stored or loaded in.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="yearlyChanges">The line's yearly changes, in any order.</param>
    /// <param name="conditionalChanges">The line's conditional changes, in any order.</param>
    /// <param name="triggerMonths">The month each trigger is expected in. A conditional change whose trigger isn't in
    /// it doesn't apply.</param>
    /// <param name="seasonalVariations">The line's seasonal variations, in any order.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static Money BaselineFor(
        IEnumerable<DatedChange> changes,
        IEnumerable<YearlyChange> yearlyChanges,
        IReadOnlyCollection<ConditionalChange> conditionalChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        IReadOnlyCollection<SeasonalVariation> seasonalVariations,
        int month)
    {
        Money amount = BaselineFor(changes, yearlyChanges, conditionalChanges, triggerMonths, month);
        foreach (SeasonalVariation variation in seasonalVariations
                     .Where(v => v.AppliesIn(month))
                     .OrderBy(v => v.Months[0])
                     .ThenBy(v => v.Percent is null)
                     .ThenBy(v => v.Id.Value))
        {
            amount = variation.Apply(amount);
        }

        return amount;
    }

    /// <summary>
    /// Which layers shape what a line plans for a month, lowest first. An event line has no baseline, so it reports
    /// only its event amount and any override; any other line reports its baseline once a dated change has started,
    /// the yearly changes, conditional changes and seasonal variations that shape the month, and any override.
    /// </summary>
    /// <param name="changes">The line's dated changes, in any order.</param>
    /// <param name="yearlyChanges">The line's yearly changes, in any order.</param>
    /// <param name="conditionalChanges">The line's conditional changes, in any order.</param>
    /// <param name="triggerMonths">The month each trigger is expected in. A conditional change whose trigger isn't in
    /// it doesn't apply.</param>
    /// <param name="overrides">The line's overrides, in any order.</param>
    /// <param name="eventAmounts">An event line's amounts; <see langword="null"/> for a line that isn't an event line.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="seasonalVariations">The line's seasonal variations; none when left out.</param>
    /// <param name="workedOut">What works out the month's amount: the line's percentage, the home loan or its payslip's last
    /// known tax. It replaces the baseline and every layer on it. <see langword="null"/> when the line plans typed amounts.</param>
    public static IReadOnlyList<PlanLayer> LayersFor(
        IReadOnlyCollection<DatedChange> changes,
        IReadOnlyCollection<YearlyChange> yearlyChanges,
        IReadOnlyCollection<ConditionalChange> conditionalChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        IReadOnlyCollection<Override> overrides,
        IReadOnlyCollection<EventAmount>? eventAmounts,
        int month,
        IReadOnlyCollection<SeasonalVariation>? seasonalVariations = null,
        PlanLayer? workedOut = null)
    {
        List<PlanLayer> layers = [];
        if (workedOut is { } layer)
        {
            layers.Add(layer);
        }
        else if (eventAmounts is null)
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

            if (seasonalVariations is not null && seasonalVariations.Any(v => v.AppliesIn(month)))
            {
                layers.Add(PlanLayer.SeasonalVariation);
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
    /// <param name="seasonalVariations">The line's seasonal variations, in any order; none when left out. A variation shapes only its open months, so a frozen month keeps what it planned.</param>
    /// <returns>What each open month plans, earliest first.</returns>
    public static IReadOnlyList<PlannedMonth> Calculate(
        IReadOnlyCollection<DatedChange> changes,
        IReadOnlyCollection<YearlyChange> yearlyChanges,
        IReadOnlyCollection<ConditionalChange> conditionalChanges,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        IReadOnlyCollection<Override> overrides,
        IReadOnlyCollection<EventAmount>? eventAmounts,
        int year,
        DateOnly currentMonth,
        IReadOnlyCollection<SeasonalVariation>? seasonalVariations = null)
    {
        seasonalVariations ??= [];
        List<PlannedMonth> plan = [];
        for (int month = 1; month <= MonthsInYear; month++)
        {
            if (BudgetCalendar.StateOf(year, month, currentMonth) == BudgetMonthState.Frozen)
            {
                continue;
            }

            Money calculated = eventAmounts is null
                ? BaselineFor(changes, yearlyChanges, conditionalChanges, triggerMonths, seasonalVariations, month)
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

    /// <summary>A seasonal variation that shapes the month.</summary>
    SeasonalVariation,

    /// <summary>An event line's amount for the month.</summary>
    Event,

    /// <summary>A percentage line's amount: its rate of what its base plans.</summary>
    Percentage,

    /// <summary>What the home loan works out for its interest or capital line.</summary>
    HomeLoan,
    /// <summary>A tax line's amount, worked out from its payslip's last known tax.</summary>
    WorkedOut,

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
