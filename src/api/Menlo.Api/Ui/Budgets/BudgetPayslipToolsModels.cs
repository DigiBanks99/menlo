using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The payslips in the side rail's Year tools: the year's payslips, each with its owner, renamable and removable, and the
/// form that adds one.
/// </summary>
/// <param name="Items">The payslips, by name; empty while there are none.</param>
/// <param name="Add">The form that adds a payslip, or null in a year whose months have all passed.</param>
/// <param name="Empty">What the list says while it is empty, or null while there are payslips.</param>
public sealed record BudgetPayslipToolsModel(IReadOnlyList<BudgetPayslipToolsItem> Items, BudgetPayslipAddFormModel? Add, string? Empty)
{
    /// <summary>The address of a year's payslips.</summary>
    public static string BaseUrl(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/payslips";

    /// <summary>The address of one payslip.</summary>
    public static string Url(int year, Guid payslipId) => $"{BaseUrl(year)}/{payslipId}";

    /// <summary>The section for a year's payslips.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="payslips">The year's payslips.</param>
    /// <param name="members">The members who have signed in.</param>
    /// <param name="categories">The budget's top-level categories, each with its subcategories.</param>
    /// <param name="me">The member using the page, who a new payslip starts out for.</param>
    public static BudgetPayslipToolsModel For(
        int year,
        DateOnly currentMonth,
        IReadOnlyList<ViewPayslipDto> payslips,
        IReadOnlyList<MemberDto> members,
        IReadOnlyList<CategoryDto> categories,
        Guid? me) =>
        new(
            [.. payslips
                .Select(payslip => BudgetPayslipToolsItem.For(year, payslip.Id, payslip.Name, payslip.OwnerId, members))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Owner, StringComparer.OrdinalIgnoreCase)],
            BudgetCalendar.FirstOpenMonth(year, currentMonth) <= 12
                ? BudgetPayslipAddFormModel.For(year, members, categories, payslips.Count > 0, me)
                : null,
            payslips.Count == 0 ? "No payslips yet." : null);
}

/// <summary>
/// A payslip in the list.
/// </summary>
/// <param name="Id">The payslip's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Owner">The name of the member it belongs to.</param>
/// <param name="EditUrl">The address of its rename form.</param>
/// <param name="EditLabel">The rename button's accessible name.</param>
/// <param name="RemoveUrl">The address that removes it.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="RemoveConfirm">What the browser asks before removing it.</param>
/// <param name="PayUrl">The address of its page: its tax and net pay.</param>
public sealed record BudgetPayslipToolsItem(
    Guid Id,
    string Name,
    string Owner,
    string EditUrl,
    string EditLabel,
    string RemoveUrl,
    string RemoveLabel,
    string RemoveConfirm,
    string PayUrl)
{
    /// <summary>The list item for a payslip.</summary>
    public static BudgetPayslipToolsItem For(int year, Guid id, string name, Guid ownerId, IReadOnlyList<MemberDto> members)
    {
        string url = BudgetPayslipToolsModel.Url(year, id);

        return new BudgetPayslipToolsItem(
            id,
            name,
            members.FirstOrDefault(member => member.Id == ownerId)?.DisplayName ?? string.Empty,
            $"{url}/edit",
            $"Rename {name}",
            url,
            $"Remove {name}",
            $"Remove {name}? Its net pay line goes too.",
            BudgetPayModel.PageUrl(year, id));
    }
}

/// <summary>
/// The form that adds a payslip: its name, whose it is and where its net pay goes.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Owners">The members who have signed in.</param>
/// <param name="Categories">Where the net pay can go: the usual place first, then the lowest-level categories.</param>
/// <param name="Name">The name typed.</param>
/// <param name="OwnerId">The owner chosen, as the form sends it.</param>
/// <param name="CategoryId">The category chosen, as the form sends it; empty for the usual place.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetPayslipAddFormModel(
    string Action,
    IReadOnlyList<MnlOption> Owners,
    IReadOnlyList<MnlOption> Categories,
    string Name,
    string OwnerId,
    string CategoryId,
    FormErrors Errors)
{
    /// <summary>The empty form for a year.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="members">The members who have signed in.</param>
    /// <param name="categories">The budget's top-level categories, each with its subcategories.</param>
    /// <param name="hasPayslips">Whether the budget has a payslip, whose category the net pay then goes in.</param>
    /// <param name="me">The member using the page, who the payslip starts out for.</param>
    public static BudgetPayslipAddFormModel For(
        int year,
        IReadOnlyList<MemberDto> members,
        IReadOnlyList<CategoryDto> categories,
        bool hasPayslips,
        Guid? me) =>
        new(
            BudgetPayslipToolsModel.BaseUrl(year),
            [.. members.Select(member => new MnlOption(member.Id.ToString(), member.DisplayName))],
            [
                new MnlOption(string.Empty, hasPayslips ? "With the other payslips" : "In a Payslips category"),
                .. BudgetLineChoices.From(categories, members, []).Categories
            ],
            string.Empty,
            (members.FirstOrDefault(member => member.Id == me) ?? members.FirstOrDefault())?.Id.ToString() ?? string.Empty,
            string.Empty,
            FormErrors.None);

    /// <summary>The form with what was typed and what was wrong with it.</summary>
    public BudgetPayslipAddFormModel With(string name, string ownerId, string categoryId, FormErrors errors) =>
        this with { Name = name, OwnerId = ownerId, CategoryId = categoryId, Errors = errors };
}

/// <summary>
/// The form that renames a payslip, in place of its row.
/// </summary>
/// <param name="Id">The payslip's ID.</param>
/// <param name="Action">Where the form sends the new name.</param>
/// <param name="CancelUrl">The address of the payslip's row, which cancelling restores.</param>
/// <param name="Name">The name typed, or the payslip's own.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetPayslipEditFormModel(Guid Id, string Action, string CancelUrl, string Name, FormErrors Errors)
{
    /// <summary>The form for a payslip, with what was typed and what was wrong with it.</summary>
    public static BudgetPayslipEditFormModel For(int year, PayslipDto payslip, string? name = null, FormErrors? errors = null)
    {
        string url = BudgetPayslipToolsModel.Url(year, payslip.Id);

        return new BudgetPayslipEditFormModel(payslip.Id, url, url, name ?? payslip.Name, errors ?? FormErrors.None);
    }
}
