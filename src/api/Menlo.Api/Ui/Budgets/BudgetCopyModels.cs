using Menlo.Api.Budget;
using Menlo.Lib.Budget.Entities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// What the side rail's Year tools section shows: the way to copy the year to the next one, the year's
/// payslips, the household's rental units, and the way to delete the year's budget.
/// </summary>
/// <param name="CopyUrl">The address of the year copy checklist.</param>
/// <param name="CopyLabel">The link's text, such as "Copy to 2027".</param>
/// <param name="Payslips">The year's payslips, with the form that adds one.</param>
/// <param name="RentalUnits">The household's rental units, with the form that adds one.</param>
/// <param name="DeleteUrl">The address of the panel that deletes the year's budget.</param>
/// <param name="DeleteLabel">The delete button's text, such as "Delete the 2027 budget".</param>
public sealed record BudgetYearToolsModel(
    string CopyUrl,
    string CopyLabel,
    BudgetPayslipToolsModel Payslips,
    BudgetRentalUnitsModel RentalUnits,
    string DeleteUrl,
    string DeleteLabel)
{
    /// <summary>The section for a year.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="rentalUnits">The household's rental units.</param>
    /// <param name="payslips">The year's payslips.</param>
    public static BudgetYearToolsModel For(int year, IReadOnlyList<RentalUnitDto> rentalUnits, BudgetPayslipToolsModel payslips) =>
        new(
            BudgetCopyPageModel.Url(year),
            $"Copy to {(year + 1).ToString(CultureInfo.InvariantCulture)}",
            payslips,
            BudgetRentalUnitsModel.For(rentalUnits),
            BudgetDeletePanelModel.Url(year),
            BudgetDeletePanelModel.Label(year));
}

/// <summary>
/// A trigger on the year copy checklist.
/// </summary>
/// <param name="Id">The trigger's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="MonthName">The month it was expected in, such as "September 2026".</param>
/// <param name="Happened">Whether it has already happened, which can't be taken back.</param>
public sealed record BudgetCopyTriggerItem(Guid Id, string Name, string MonthName, bool Happened);

/// <summary>
/// A line on the year copy checklist.
/// </summary>
/// <param name="Id">The line's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="CategoryName">The name of its category.</param>
public sealed record BudgetCopyLineItem(Guid Id, string Name, string CategoryName);

/// <summary>
/// The year copy checklist page: which triggers happened, which event lines to keep, and whether to dismiss the lines
/// planned at R0 all year.
/// </summary>
/// <param name="Year">The year being copied.</param>
/// <param name="NextYear">The year it is copied to.</param>
/// <param name="Title">The page's title.</param>
/// <param name="Action">Where the confirmation posts.</param>
/// <param name="BackUrl">The address of the year's budget.</param>
/// <param name="Triggers">The year's triggers, earliest month first.</param>
/// <param name="EventLines">The year's event lines, to keep or dismiss.</param>
/// <param name="ZeroLines">The lines planned at R0 all year.</param>
/// <param name="Carries">What next year gets, in plain sentences.</param>
/// <param name="Taken">Why the copy can't be made, or null when next year has no budget yet.</param>
public sealed record BudgetCopyPageModel(
    int Year,
    int NextYear,
    string Title,
    string Action,
    string BackUrl,
    IReadOnlyList<BudgetCopyTriggerItem> Triggers,
    IReadOnlyList<BudgetCopyLineItem> EventLines,
    IReadOnlyList<BudgetCopyLineItem> ZeroLines,
    IReadOnlyList<string> Carries,
    string? Taken)
{
    /// <summary>The address of a year's copy checklist.</summary>
    public static string Url(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/copy";

    /// <summary>The page for a year.</summary>
    /// <param name="year">The year being copied.</param>
    /// <param name="checklist">What the copy asks about.</param>
    /// <param name="years">The years that have a budget.</param>
    public static BudgetCopyPageModel For(int year, CopyChecklistDto checklist, IReadOnlyList<int> years)
    {
        int next = year + 1;
        string nextText = next.ToString(CultureInfo.InvariantCulture);

        return new BudgetCopyPageModel(
            year,
            next,
            $"Copy {year.ToString(CultureInfo.InvariantCulture)} to {nextText}",
            Url(year),
            new BudgetQuery(year).Url(),
            [.. checklist.Triggers.Select(t => new BudgetCopyTriggerItem(
                t.Id,
                t.Name,
                BudgetPlanFormModel.MonthName(year, t.ExpectedMonth),
                t.State == TriggerState.Realized))],
            [.. checklist.EventLines.Select(l => new BudgetCopyLineItem(l.Id, l.Name, l.CategoryName))],
            [.. checklist.ZeroLines.Select(l => new BudgetCopyLineItem(l.Id, l.Name, l.CategoryName))],
            [
                $"The categories and lines carry to {nextText}, each line keeping its identity.",
                $"Each line's baseline becomes this December's, with every dated change applied.",
                "Yearly changes are planned again at last year's rate.",
                "Seasonal variations and proposals carry over.",
                "Triggers that happened are folded into the baseline; ones still expected carry, with a past month moved to January.",
                "Overrides and actuals stay behind."
            ],
            years.Contains(next) ? $"{nextText} already has a budget, and a copy can't be merged into it." : null);
    }
}
