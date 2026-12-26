using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The panel that deletes a year's budget: what goes with it, and the form that asks for the year, or why it can't be
/// deleted.
/// </summary>
/// <param name="Title">The panel's heading, such as "Delete the 2027 budget".</param>
/// <param name="Form">The form, or the reason in its place.</param>
public sealed record BudgetDeletePanelModel(string Title, BudgetDeleteFormModel Form)
{
    /// <summary>The address of a year's delete panel, which its form posts to as well.</summary>
    public static string Url(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/delete";

    /// <summary>What the button and the panel call it.</summary>
    public static string Label(int year) => $"Delete the {year.ToString(CultureInfo.InvariantCulture)} budget";

    /// <summary>The panel for a year's budget.</summary>
    public static BudgetDeletePanelModel For(BudgetDeletionDto deletion, string? refusal) =>
        new(Label(deletion.Year), BudgetDeleteFormModel.For(deletion, refusal));
}

/// <summary>
/// The form that deletes a year's budget once the year is typed.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Loses">What goes with the budget.</param>
/// <param name="Keeps">What stays.</param>
/// <param name="FieldLabel">What the field asks for, such as "Type 2027 to confirm".</param>
/// <param name="ButtonLabel">The button's text.</param>
/// <param name="ConfirmYear">What was typed.</param>
/// <param name="Refusal">Why the budget can't be deleted, shown in place of the form, or null when it can.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetDeleteFormModel(
    string Action,
    string Loses,
    string Keeps,
    string FieldLabel,
    string ButtonLabel,
    string ConfirmYear,
    string? Refusal,
    FormErrors Errors)
{
    /// <summary>The empty form for a year's budget.</summary>
    /// <param name="deletion">What goes with the budget.</param>
    /// <param name="refusal">Why it can't be deleted, or null when it can.</param>
    public static BudgetDeleteFormModel For(BudgetDeletionDto deletion, string? refusal)
    {
        string year = deletion.Year.ToString(CultureInfo.InvariantCulture);

        return new BudgetDeleteFormModel(
            BudgetDeletePanelModel.Url(deletion.Year),
            LosesText(deletion, year),
            "Beneficiary tags and rental units stay, and so do other years' budgets.",
            $"Type {year} to confirm",
            BudgetDeletePanelModel.Label(deletion.Year),
            string.Empty,
            refusal,
            FormErrors.None);
    }

    /// <summary>The form with what was typed, when it isn't the budget's year.</summary>
    public BudgetDeleteFormModel WithWrongYear(int year, string typed) => this with
    {
        ConfirmYear = typed,
        Errors = FormErrors.None.Add("confirmYear", $"Type {year.ToString(CultureInfo.InvariantCulture)} to delete this budget.")
    };

    private static string LosesText(BudgetDeletionDto deletion, string year)
    {
        string[] parts =
        [
            .. new[]
            {
                Count(deletion.Categories, "category", "categories"),
                Count(deletion.Lines, "line", "lines"),
                Count(deletion.Payslips, "payslip", "payslips"),
                Count(deletion.Triggers, "trigger", "triggers"),
                Count(deletion.Proposals, "proposal", "proposals")
            }.OfType<string>()
        ];

        return parts.Length switch
        {
            0 => $"The {year} budget is empty. Deleting it can't be undone.",
            1 => $"The {year} budget goes for good, with its {parts[0]}. This can't be undone.",
            _ => $"The {year} budget goes for good, with its {string.Join(", ", parts[..^1])} and {parts[^1]}. This can't be undone."
        };
    }

    private static string? Count(int count, string one, string many) => count switch
    {
        0 => null,
        1 => $"1 {one}",
        _ => $"{count.ToString(CultureInfo.InvariantCulture)} {many}"
    };
}
