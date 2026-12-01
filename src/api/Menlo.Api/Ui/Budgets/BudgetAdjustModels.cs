using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The panel a line's Adjust button opens: one action per kind of change to the line. Choosing one loads its small
/// form beneath the list. Later kinds of change add an action here.
/// </summary>
/// <param name="Title">The panel's heading: the line's name.</param>
/// <param name="Subtitle">What the panel is for.</param>
/// <param name="Actions">The kinds of change on offer.</param>
public sealed record BudgetAdjustPanelModel(string Title, string Subtitle, IReadOnlyList<BudgetAdjustAction> Actions)
{
    /// <summary>The id of the element a chosen action's form loads into.</summary>
    public const string SlotId = "budget-adjust-slot";

    /// <summary>The selector of that element.</summary>
    public const string SlotSelector = "#" + SlotId;

    /// <summary>The address of a line's Adjust panel.</summary>
    public static string Url(int year, Guid lineId) => $"{BudgetLineFormModel.LineUrl(year, lineId)}/adjust";

    /// <summary>The panel for a line.</summary>
    public static BudgetAdjustPanelModel For(int year, PlanLineDto line) =>
        new(
            line.Name,
            "Choose how to change this line's plan.",
            [new BudgetAdjustAction("From a month onwards", "from-month", BudgetAdjustFromFormModel.FormUrl(year, line.Id))]);
}

/// <summary>A kind of change on the Adjust menu.</summary>
/// <param name="Label">The button's text.</param>
/// <param name="Key">A short name for the action, used in test ids.</param>
/// <param name="Url">The address of the action's form.</param>
public sealed record BudgetAdjustAction(string Label, string Key, string Url);

/// <summary>
/// The "From a month onwards" form: a dated change to one line alone, the amount it plans from a month to December.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can start in: the current month to December.</param>
/// <param name="FromMonth">The month chosen, as the form sends it.</param>
/// <param name="Amount">The amount typed, or the line's planned amount in the first month offered.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetAdjustFromFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string FromMonth,
    string Amount,
    string? Message,
    FormErrors Errors)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/from-month";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustFromFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? fromMonth = null,
        string? amount = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = fromMonth is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == fromMonth)
            ? fromMonth
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;
        string text = amount ?? (open.Length > 0 ? line.Months[open[0] - 1].ToString("0.00", CultureInfo.InvariantCulture) : string.Empty);

        return new BudgetAdjustFromFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            text,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None);
    }
}
