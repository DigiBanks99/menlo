using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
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
        line.LineType == LineType.Event
            // An event line has no baseline to change: it has amounts in chosen months
            ? new(
                line.Name,
                "Choose how to change this line's plan.",
                [new BudgetAdjustAction("Event amounts", "event-amounts", BudgetAdjustEventAmountsFormModel.FormUrl(year, line.Id))])
            : new(
                line.Name,
                "Choose how to change this line's plan.",
                [
                    new BudgetAdjustAction("From a month onwards", "from-month", BudgetAdjustFromFormModel.FormUrl(year, line.Id)),
                    new BudgetAdjustAction("Only in one month", "one-month", BudgetAdjustOneMonthFormModel.FormUrl(year, line.Id)),
                    new BudgetAdjustAction("Every year from a month", "yearly", BudgetAdjustYearlyFormModel.FormUrl(year, line.Id))
                ]);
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

/// <summary>
/// The "Only in one month" form: an override of one month of one line, with the overrides the line already has, each
/// with the amount beneath it and a way to remove it.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can override: the current month to December.</param>
/// <param name="Month">The month chosen, as the form sends it.</param>
/// <param name="Amount">The amount typed, or the line's planned amount in the first month offered.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Overrides">The line's overrides in months that can still change, earliest first.</param>
public sealed record BudgetAdjustOneMonthFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string Month,
    string Amount,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustOverride> Overrides)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/one-month";

    /// <summary>The address that removes the override on a month.</summary>
    public static string RemoveUrl(int year, Guid lineId, int month) =>
        $"{FormUrl(year, lineId)}/{month.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustOneMonthFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? month = null,
        string? amount = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = month is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == month)
            ? month
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;
        string text = amount ?? (open.Length > 0 ? line.Months[open[0] - 1].ToString("0.00", CultureInfo.InvariantCulture) : string.Empty);

        return new BudgetAdjustOneMonthFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            text,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. open
                    .Select(m => (Month: m, Layer: line.MonthLayers?.FirstOrDefault(l => l.Month == m)))
                    .Where(x => x.Layer?.CalculatedAmount is not null)
                    .Select(x => new BudgetAdjustOverride(
                        BudgetPlanFormModel.MonthName(year, x.Month),
                        MoneyFormat.Number(line.Months[x.Month - 1]),
                        MoneyFormat.Number(x.Layer!.CalculatedAmount!.Value),
                        RemoveUrl(year, line.Id, x.Month),
                        $"Remove the override on {BudgetPlanFormModel.MonthName(year, x.Month)}"))
            ]);
    }
}

/// <summary>An override a line already has, shown in the "Only in one month" form.</summary>
/// <param name="MonthName">The month, such as "September 2026".</param>
/// <param name="Amount">What the month plans, such as "2 500.00".</param>
/// <param name="Calculated">What it would plan without the override, such as "2 200.00".</param>
/// <param name="RemoveUrl">The address that removes the override.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
public sealed record BudgetAdjustOverride(string MonthName, string Amount, string Calculated, string RemoveUrl, string RemoveLabel);

/// <summary>
/// The "Event amounts" form of an event line: the amount it plans in a month, with the amounts it already has and a way
/// to remove each. Months without an amount plan R0.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can set: the current month to December.</param>
/// <param name="Month">The month chosen, as the form sends it.</param>
/// <param name="Amount">The amount typed.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Amounts">The line's event amounts in months that can still change, earliest first.</param>
public sealed record BudgetAdjustEventAmountsFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string Month,
    string Amount,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustEventAmount> Amounts)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/event-amounts";

    /// <summary>The address that removes the amount in a month.</summary>
    public static string RemoveUrl(int year, Guid lineId, int month) =>
        $"{FormUrl(year, lineId)}/{month.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The form for an event line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustEventAmountsFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? month = null,
        string? amount = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = month is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == month)
            ? month
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;

        return new BudgetAdjustEventAmountsFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            amount ?? string.Empty,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. open
                    .Where(m => line.MonthLayers?.FirstOrDefault(l => l.Month == m)?.Layers.Contains("Event") == true)
                    .Select(m => new BudgetAdjustEventAmount(
                        BudgetPlanFormModel.MonthName(year, m),
                        MoneyFormat.Number(line.Months[m - 1]),
                        RemoveUrl(year, line.Id, m),
                        $"Remove the event amount in {BudgetPlanFormModel.MonthName(year, m)}"))
            ]);
    }
}

/// <summary>An amount an event line already has, shown in the "Event amounts" form.</summary>
/// <param name="MonthName">The month, such as "September 2026".</param>
/// <param name="Amount">What the month plans, such as "2 500.00".</param>
/// <param name="RemoveUrl">The address that removes the amount.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
public sealed record BudgetAdjustEventAmount(string MonthName, string Amount, string RemoveUrl, string RemoveLabel);

/// <summary>
/// The "Every year from a month" form: a yearly change to one line, a percentage or an amount from a month onwards,
/// with the yearly changes the line already has and a way to remove each.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can start in: the current month to December.</param>
/// <param name="FromMonth">The month chosen, as the form sends it.</param>
/// <param name="Kinds">The two ways to give the change: a percentage or an amount.</param>
/// <param name="Kind">The way chosen, <c>percent</c> or <c>amount</c>.</param>
/// <param name="Value">What was typed: the percentage or the amount.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Changes">The line's yearly changes, earliest month first.</param>
public sealed record BudgetAdjustYearlyFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string FromMonth,
    IReadOnlyList<MnlOption> Kinds,
    string Kind,
    string Value,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustYearlyChange> Changes)
{
    /// <summary>The form value of a percentage.</summary>
    public const string Percent = "percent";

    /// <summary>The form value of an amount.</summary>
    public const string Amount = "amount";

    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/yearly";

    /// <summary>The address that removes a yearly change.</summary>
    public static string RemoveUrl(int year, Guid lineId, Guid changeId) => $"{FormUrl(year, lineId)}/{changeId}";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustYearlyFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? fromMonth = null,
        string? kind = null,
        string? value = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = fromMonth is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == fromMonth)
            ? fromMonth
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;

        return new BudgetAdjustYearlyFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            [new MnlOption(Percent, "Percentage (%)"), new MnlOption(Amount, "Amount (rand)")],
            kind == Amount ? Amount : Percent,
            value ?? string.Empty,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. (line.YearlyChanges ?? [])
                    .OrderBy(c => c.FromMonth)
                    .Select(c =>
                    {
                        string rate = c.Percent is { } percent
                            ? $"{Sign(percent)}{MoneyFormat.Editable(percent)}%"
                            : $"{Sign(c.Amount ?? 0m)}{MoneyFormat.Number(c.Amount ?? 0m)}";
                        string month = BudgetPlanFormModel.MonthName(year, c.FromMonth);
                        return new BudgetAdjustYearlyChange(month, rate, RemoveUrl(year, line.Id, c.Id), $"Remove the yearly change from {month}");
                    })
            ]);
    }

    private static string Sign(decimal value) => value > 0 ? "+" : string.Empty;
}

/// <summary>A yearly change a line already has, shown in the "Every year from a month" form.</summary>
/// <param name="MonthName">The month it starts in, such as "September 2026".</param>
/// <param name="Rate">The change, such as "+10%" or "-150.00".</param>
/// <param name="RemoveUrl">The address that removes the change.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
public sealed record BudgetAdjustYearlyChange(string MonthName, string Rate, string RemoveUrl, string RemoveLabel);
