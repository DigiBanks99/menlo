using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// What the side rail's Triggers section shows: the year's triggers, earliest month first, and the form that adds one.
/// </summary>
/// <param name="Items">The triggers; empty while there are none.</param>
/// <param name="Add">The form that adds a trigger.</param>
/// <param name="Empty">What the list says while it is empty, or null while there are triggers.</param>
/// <param name="Folded">The triggers year copy folded into the year as happened, each with its "Not happened" button; empty
/// when the budget folded nothing.</param>
public sealed record BudgetTriggersModel(
    IReadOnlyList<BudgetTriggerItem> Items,
    BudgetTriggerAddFormModel Add,
    string? Empty,
    IReadOnlyList<BudgetTriggerItem> Folded)
{
    /// <summary>The address of a year's triggers.</summary>
    public static string BaseUrl(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/triggers";

    /// <summary>The address of one trigger.</summary>
    public static string Url(int year, Guid triggerId) => $"{BaseUrl(year)}/{triggerId}";

    /// <summary>The address that marks a trigger as happened.</summary>
    public static string RealizeUrl(int year, Guid triggerId) => $"{Url(year, triggerId)}/realize";

    /// <summary>The section for a year's triggers.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="triggers">The year's triggers.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="emptyText">What the list says while there are no triggers.</param>
    /// <param name="folded">The triggers year copy folded into the year; none when the budget folded nothing.</param>
    /// <param name="previewed">The triggers as the page's plan has them, with the previewed proposals' new and moved ones;
    /// <see langword="null"/> lists <paramref name="triggers"/>.</param>
    /// <param name="workingId">The proposal the member is working on, or <see langword="null"/>.</param>
    public static BudgetTriggersModel For(
        int year,
        IReadOnlyList<TriggerDto> triggers,
        DateOnly currentMonth,
        string emptyText,
        IReadOnlyList<FoldedTriggerDto>? folded = null,
        IReadOnlyList<PreviewTriggerDto>? previewed = null,
        Guid? workingId = null)
    {
        PreviewTriggerDto[] shown = [.. previewed ?? triggers.Select(BudgetTriggerItem.AsStored)];

        return new BudgetTriggersModel(
            [.. shown.OrderBy(t => t.Trigger.ExpectedMonth).ThenBy(t => t.Trigger.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => BudgetTriggerItem.For(year, t, currentMonth, workingId))],
            BudgetTriggerAddFormModel.For(year, currentMonth),
            shown.Length == 0 ? emptyText : null,
            [.. (folded ?? []).Select(f => BudgetTriggerItem.ForFolded(year, f, currentMonth))]);
    }

    /// <summary>The address that puts a folded trigger back.</summary>
    public static string FoldedNotHappenedUrl(int year, Guid foldedTriggerId) => $"{BaseUrl(year)}/folded/{foldedTriggerId}/not-happened";
}

/// <summary>
/// A trigger in the list.
/// </summary>
/// <param name="Id">The trigger's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="MonthName">The month it is expected in, such as "September 2026".</param>
/// <param name="StateLabel">"Expected", "Overdue" (expected in a month that has passed) or "Happened".</param>
/// <param name="StateTone">The tone of the state's badge.</param>
/// <param name="CanPutBack">Whether the trigger can be put back: it has happened and its year still has an open month.</param>
/// <param name="EditUrl">The address of its edit form.</param>
/// <param name="RealizeUrl">The address that marks it as happened.</param>
/// <param name="NotHappenedUrl">The address that puts it back to expected.</param>
/// <param name="EditLabel">The edit button's accessible name.</param>
/// <param name="RealizeLabel">The "happened" button's accessible name.</param>
/// <param name="NotHappenedLabel">The "Not happened" button's accessible name.</param>
/// <param name="CanEdit">Whether it can be edited: it is still expected, and it is the plan's or new in the proposal the
/// member is working on.</param>
/// <param name="CanRealize">Whether it can be marked as happened: it is still expected, and it is the plan's.</param>
/// <param name="ProposedLabel">"New in the proposal" for a trigger that exists only in a proposal; otherwise null.</param>
/// <param name="WasName">The name the plan has when a proposal renames it, or null.</param>
/// <param name="WasMonthName">The month the plan has when a proposal moves it, or null.</param>
/// <param name="Remove">The button that removes it from the plan, or null for a trigger that isn't the plan's: one new in a
/// proposal, or one carried as happened.</param>
public sealed record BudgetTriggerItem(
    Guid Id,
    string Name,
    string MonthName,
    string StateLabel,
    MnlTone StateTone,
    bool CanPutBack,
    string EditUrl,
    string RealizeUrl,
    string NotHappenedUrl,
    string EditLabel,
    string RealizeLabel,
    string NotHappenedLabel,
    bool CanEdit = false,
    bool CanRealize = false,
    string? ProposedLabel = null,
    string? WasName = null,
    string? WasMonthName = null,
    BudgetTriggerRemoval? Remove = null)
{
    /// <summary>A trigger of the plan that no proposal changes.</summary>
    public static PreviewTriggerDto AsStored(TriggerDto trigger) => new(trigger, null, trigger.Name, trigger.ExpectedMonth);

    /// <summary>The list row for a trigger of the plan.</summary>
    public static BudgetTriggerItem For(int year, TriggerDto trigger, DateOnly currentMonth) =>
        For(year, AsStored(trigger), currentMonth, workingId: null);

    /// <summary>The list row for a trigger as the previewed proposals leave it.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="previewed">The trigger.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="workingId">The proposal the member is working on, or <see langword="null"/>.</param>
    public static BudgetTriggerItem For(int year, PreviewTriggerDto previewed, DateOnly currentMonth, Guid? workingId)
    {
        TriggerDto trigger = previewed.Trigger;
        bool isNew = previewed.ProposalId is not null;
        bool realized = trigger.State == TriggerState.Realized;
        bool overdue = !realized && BudgetCalendar.StateOf(year, trigger.ExpectedMonth, currentMonth) == BudgetMonthState.Frozen;
        string url = BudgetTriggersModel.Url(year, trigger.Id);

        return new BudgetTriggerItem(
            trigger.Id,
            trigger.Name,
            BudgetPlanFormModel.MonthName(year, trigger.ExpectedMonth),
            realized ? "Happened" : overdue ? "Overdue" : "Expected",
            realized ? MnlTone.Success : overdue ? MnlTone.Warning : MnlTone.Info,
            realized && BudgetCalendar.FirstOpenMonth(year, currentMonth) <= 12,
            $"{url}/edit",
            BudgetTriggersModel.RealizeUrl(year, trigger.Id),
            $"{url}/not-happened",
            $"Edit {trigger.Name}",
            $"Mark {trigger.Name} as happened",
            "Not happened",
            !realized && (!isNew || previewed.ProposalId == workingId),
            !realized && !isNew,
            isNew ? "New in the proposal" : null,
            previewed.StoredName is { } name && name != trigger.Name ? name : null,
            previewed.StoredMonth is { } month && month != trigger.ExpectedMonth ? BudgetPlanFormModel.MonthName(year, month) : null,
            isNew ? null : new BudgetTriggerRemoval(url, $"Remove {trigger.Name}", $"Remove {trigger.Name}? This can't be undone."));
    }

    /// <summary>The list row for a trigger the budget folded in as happened: it can only be put back.</summary>
    public static BudgetTriggerItem ForFolded(int year, FoldedTriggerDto folded, DateOnly currentMonth) =>
        new(
            folded.Id,
            folded.Name,
            BudgetPlanFormModel.MonthName(year, folded.ExpectedMonth),
            "Happened",
            MnlTone.Success,
            BudgetCalendar.FirstOpenMonth(year, currentMonth) <= 12,
            string.Empty,
            string.Empty,
            BudgetTriggersModel.FoldedNotHappenedUrl(year, folded.Id),
            string.Empty,
            string.Empty,
            "Not happened");
}

/// <summary>
/// The button that removes a trigger.
/// </summary>
/// <param name="Url">The address that removes it.</param>
/// <param name="Label">The button's accessible name.</param>
/// <param name="Confirm">What the browser asks first.</param>
public sealed record BudgetTriggerRemoval(string Url, string Label, string Confirm);

/// <summary>
/// The form that adds a trigger: a name and the month it is expected in.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can be expected in: the current month to December.</param>
/// <param name="Name">The name typed.</param>
/// <param name="Month">The month chosen, as the form sends it.</param>
/// <param name="Message">Why a trigger can't be added, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetTriggerAddFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string Name,
    string Month,
    string? Message,
    FormErrors Errors)
{
    /// <summary>The empty form for a year.</summary>
    public static BudgetTriggerAddFormModel For(
        int year,
        DateOnly currentMonth,
        string? name = null,
        string? month = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = month is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == month)
            ? month
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;

        return new BudgetTriggerAddFormModel(
            BudgetTriggersModel.BaseUrl(year),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            name ?? string.Empty,
            chosen,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} has passed: nothing can be expected in it." : null,
            errors ?? FormErrors.None);
    }
}

/// <summary>
/// The form that renames a trigger or moves it, in place of its row.
/// </summary>
/// <param name="Id">The trigger's ID.</param>
/// <param name="Action">Where the form sends the change.</param>
/// <param name="CancelUrl">The address of the trigger's row, which cancelling restores.</param>
/// <param name="Months">The months it can move to: the current month to December, and the one it is in.</param>
/// <param name="Name">The name.</param>
/// <param name="Month">The month chosen, as the form sends it.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetTriggerEditFormModel(
    Guid Id,
    string Action,
    string CancelUrl,
    IReadOnlyList<MnlOption> Months,
    string Name,
    string Month,
    FormErrors Errors)
{
    /// <summary>The form for a trigger, filled with what was typed, or with the trigger's own values.</summary>
    public static BudgetTriggerEditFormModel For(
        int year,
        TriggerDto trigger,
        DateOnly currentMonth,
        string? name = null,
        string? month = null,
        FormErrors? errors = null)
    {
        // A month that has passed stays on offer while the trigger is in it, so saving a rename doesn't move it
        int[] choices = [.. BudgetPlanFormModel.OpenMonths(year, currentMonth).Append(trigger.ExpectedMonth).Distinct().Order()];
        string url = BudgetTriggersModel.Url(year, trigger.Id);
        string chosen = month is not null && choices.Any(m => m.ToString(CultureInfo.InvariantCulture) == month)
            ? month
            : trigger.ExpectedMonth.ToString(CultureInfo.InvariantCulture);

        return new BudgetTriggerEditFormModel(
            trigger.Id,
            url,
            url,
            [.. choices.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            name ?? trigger.Name,
            chosen,
            errors ?? FormErrors.None);
    }
}
