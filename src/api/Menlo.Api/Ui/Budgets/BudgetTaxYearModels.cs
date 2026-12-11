using Menlo.Api.Budget;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// One month of a rental unit's tax-year report.
/// </summary>
/// <param name="Month">The month, such as "March 2026".</param>
/// <param name="Amount">The month's rental profit, such as "-1 200.00".</param>
/// <param name="Label">"Actual", "Planned" or "Projected": where the amount comes from.</param>
public sealed record BudgetTaxYearMonthRow(string Month, string Amount, string Label)
{
    /// <summary>The value of the amount's data-sign: "negative" below zero, otherwise "positive".</summary>
    public string Sign => Amount.StartsWith('\u2212') ? "negative" : "positive";

    /// <summary>The value of the row's data-label, which the CSS styles: "actual", "planned" or "projected".</summary>
    public string LabelKey => Label.ToLowerInvariant();
}

/// <summary>
/// The "Tax year" switch on a rental unit's view and, while it is on, the unit's rental profit for the tax year, March to
/// February, across the two budgets it spans.
/// </summary>
/// <param name="IsOn">Whether the report is shown.</param>
/// <param name="SwitchUrl">The address that turns the report on, or off while it is on.</param>
/// <param name="Title">The report's heading, such as "Tax year March 2026 to February 2027".</param>
/// <param name="Months">The twelve months, March first; empty while the switch is off.</param>
/// <param name="Total">The twelve months added up; null while the switch is off.</param>
public sealed record BudgetTaxYearModel(
    bool IsOn,
    string SwitchUrl,
    string Title,
    IReadOnlyList<BudgetTaxYearMonthRow> Months,
    string? Total)
{
    /// <summary>The value of the total's data-sign: "negative" below zero, otherwise "positive".</summary>
    public string TotalSign => Total is not null && Total.StartsWith('\u2212') ? "negative" : "positive";

    /// <summary>
    /// The switch and report for a rental unit's view.
    /// </summary>
    /// <param name="query">The page's state, whose year is the year the tax year starts in.</param>
    /// <param name="report">The report; none while the switch is off.</param>
    public static BudgetTaxYearModel For(BudgetQuery query, RentalTaxYearDto? report)
    {
        string start = query.Year.ToString(CultureInfo.InvariantCulture);
        string title = $"Tax year March {start} to February {(query.Year + 1).ToString(CultureInfo.InvariantCulture)}";

        return new BudgetTaxYearModel(
            query.TaxYear,
            query.ToggleTaxYear(),
            title,
            [.. (report?.Months ?? []).Select(month => new BudgetTaxYearMonthRow(
                BudgetPlanFormModel.MonthName(month.Year, month.Month),
                MoneyFormat.Rand(month.Amount),
                month.Label))],
            report is null ? null : MoneyFormat.Rand(report.Total));
    }
}
