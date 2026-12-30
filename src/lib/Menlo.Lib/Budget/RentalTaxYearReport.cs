using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// What a month of a tax-year report is worked out from.
/// </summary>
public enum TaxYearMonthLabel
{
    /// <summary>A month that is over: what was recorded, with the plan standing in where nothing was.</summary>
    Actual,

    /// <summary>The current month or one to come, in a year that has a budget: what the budget plans.</summary>
    Planned,

    /// <summary>A month in a year with no budget: the last budget's December plan, with its yearly changes due.</summary>
    Projected
}

/// <summary>
/// One of the two budgets a tax year spans, with what is needed to read a rental unit's profit from it.
/// </summary>
/// <param name="Year">The budget's calendar year.</param>
/// <param name="Lines">The budget's lines, with their planned amounts, rental shares and yearly changes.</param>
/// <param name="Actuals">What the year's payments add up to.</param>
/// <param name="TriggerMonths">The month each of the budget's triggers is expected in, from
/// <see cref="Budget.Entities.Budget.TriggerMonths"/>, or <see langword="null"/> when the budget has none.</param>
public sealed record TaxYearBudget(
    int Year,
    IReadOnlyCollection<Line> Lines,
    Actuals Actuals,
    IReadOnlyDictionary<TriggerId, int>? TriggerMonths = null);

/// <summary>
/// A rental unit's rental profit in one month of a tax year.
/// </summary>
/// <param name="Year">The calendar year the month is in.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Profit">The utility recovery less the rental shares, in rand.</param>
/// <param name="Label">Whether the figure is actual, planned or projected.</param>
public sealed record RentalTaxYearMonth(int Year, int Month, decimal Profit, TaxYearMonthLabel Label);

/// <summary>
/// A rental unit's rental profit for a tax year, March to February, across the two budgets it spans. Past months use
/// actuals and the rest of a budget's year uses its plan. A month in a year with no budget is projected from the
/// last budget's December plan, with any yearly change due by that month, and nothing else. There is one figure per
/// rental unit.
/// </summary>
/// <param name="RentalUnitId">The rental unit.</param>
/// <param name="StartYear">The calendar year the tax year starts in, in March.</param>
/// <param name="Months">The twelve months, March first.</param>
/// <param name="Total">The twelve months' rental profit added up.</param>
public sealed record RentalTaxYearReport(
    RentalUnitId RentalUnitId,
    int StartYear,
    IReadOnlyList<RentalTaxYearMonth> Months,
    decimal Total)
{
    /// <summary>The month a tax year starts in.</summary>
    public const int FirstMonth = 3;

    private const decimal Whole = 100m;
    private const string Currency = "ZAR";

    /// <summary>
    /// Works out a rental unit's rental profit for a tax year.
    /// </summary>
    /// <param name="startYear">The calendar year the tax year starts in.</param>
    /// <param name="rentalUnitId">The rental unit.</param>
    /// <param name="first">The budget of the start year, which covers March to December.</param>
    /// <param name="second">The budget of the next year, which covers January and February, or
    /// <see langword="null"/> when it has none.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    public static RentalTaxYearReport Of(
        int startYear,
        RentalUnitId rentalUnitId,
        TaxYearBudget first,
        TaxYearBudget? second,
        DateOnly currentMonth)
    {
        RentalView firstView = RentalView.Of(first.Year, rentalUnitId, first.Lines, first.Actuals, currentMonth, first.TriggerMonths);
        RentalView? secondView = second is null
            ? null
            : RentalView.Of(second.Year, rentalUnitId, second.Lines, second.Actuals, currentMonth, second.TriggerMonths);
        TaxYearBudget last = second ?? first;

        List<RentalTaxYearMonth> months = [];
        for (int i = 0; i < PlanCalculator.MonthsInYear; i++)
        {
            int month = ((FirstMonth - 1 + i) % PlanCalculator.MonthsInYear) + 1;
            int year = month >= FirstMonth ? startYear : startYear + 1;
            RentalView? view = year == startYear ? firstView : secondView;
            if (view is null)
            {
                months.Add(new RentalTaxYearMonth(year, month, ProjectedProfit(last, rentalUnitId, month), TaxYearMonthLabel.Projected));
                continue;
            }

            RentalViewMonth figures = view.Months[month - 1];
            months.Add(figures.State == BudgetMonthState.Frozen
                ? new RentalTaxYearMonth(year, month, figures.ProfitActual, TaxYearMonthLabel.Actual)
                : new RentalTaxYearMonth(year, month, figures.ProfitPlanned, TaxYearMonthLabel.Planned));
        }

        return new RentalTaxYearReport(rentalUnitId, startYear, months, months.Sum(m => m.Profit));
    }

    // A month beyond the last budget: each line's December plan, raised or lowered by the yearly changes that have
    // started by the month, as year copy would plan them again. Event lines plan their own amounts, so they have no
    // December amount to carry, and a line that follows inflation leaves its yearly changes behind.
    private static readonly IReadOnlyDictionary<TriggerId, int> NoTriggers = new Dictionary<TriggerId, int>();

    private static decimal ProjectedProfit(TaxYearBudget last, RentalUnitId rentalUnitId, int month)
    {
        decimal profit = 0m;
        foreach (Line line in last.Lines.Where(l => l.LineType != LineType.Event))
        {
            decimal share = line.Direction == LineDirection.Income
                ? (line.RentalUnitId == rentalUnitId ? Whole : 0m)
                : line.RentalShareFor(rentalUnitId, PlanCalculator.MonthsInYear, last.TriggerMonths ?? NoTriggers);
            if (share == 0m)
            {
                continue;
            }

            decimal december = line.PlannedAmounts.FirstOrDefault(p => p.Month == PlanCalculator.MonthsInYear)?.Amount.Amount ?? 0m;
            Money projected = Money.Create(december, Currency).Value;
            foreach (YearlyChange yearly in line.YearlyChanges.Where(y => !line.FollowsInflation && y.FromMonth <= month).OrderBy(y => y.FromMonth))
            {
                projected = yearly.Apply(projected);
            }

            decimal part = projected.Amount * share / Whole;
            profit += line.Direction == LineDirection.Income ? part : -part;
        }

        return profit;
    }
}
