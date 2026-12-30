using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Components;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// The global variables section of Settings.
/// </summary>
/// <param name="Variables">Every variable, in the order shown.</param>
public sealed record GlobalVariablesModel(IReadOnlyList<GlobalVariableRow> Variables)
{
    /// <summary>The id of the section, which a change replaces.</summary>
    public const string Id = "global-variables";

    /// <summary>A CSS selector for the section.</summary>
    public const string Selector = "#" + Id;

    /// <summary>The address of the section, with one variable's history open or with none.</summary>
    public static string Url(GlobalVariableKind? history) =>
        history is { } kind ? $"{SettingsSections.GlobalVariables}?history={GlobalVariablePresentation.Slug(kind)}" : SettingsSections.GlobalVariables;
}

/// <summary>
/// One variable in the section.
/// </summary>
/// <param name="Slug">Its name in an address.</param>
/// <param name="Name">Its name.</param>
/// <param name="Purpose">What it is for.</param>
/// <param name="Value">Today's value when it is a single figure, or null.</param>
/// <param name="Members">Today's value for each member, when that is what the variable holds.</param>
/// <param name="Since">Since when today's value counts, or null when there is none.</param>
/// <param name="Coming">The next value and when it starts, or null when none is coming.</param>
/// <param name="FormUrl">Where the form that adds a value is, or null for someone who can only view.</param>
/// <param name="Action">What the button says.</param>
/// <param name="HistoryUrl">The address that opens or closes the history, or null when it has no values.</param>
/// <param name="History">Every value, the latest date first, or null while the history is closed.</param>
/// <param name="TakesFocus">Whether the variable's name takes focus, because the button that had it is gone.</param>
public sealed record GlobalVariableRow(
    string Slug,
    string Name,
    string Purpose,
    string? Value,
    IReadOnlyList<GlobalVariableMember> Members,
    string? Since,
    string? Coming,
    string? FormUrl,
    string Action,
    string? HistoryUrl,
    IReadOnlyList<GlobalVariableHistoryRow>? History,
    bool TakesFocus)
{
    /// <summary>The id of the button, which keeps focus when the section is replaced.</summary>
    public string ButtonId => $"{Slug}-change";

    /// <summary>The id of the link that opens the history, which keeps focus when the section is replaced.</summary>
    public string HistoryId => $"{Slug}-history";

    /// <summary>The button's accessible name, which says which variable it is for.</summary>
    public string ActionLabel => $"{Action} the {Name.ToLowerInvariant()}";

    /// <summary>The accessible name of the history's link.</summary>
    public string HistoryLabel => $"History of the {Name.ToLowerInvariant()}";

    internal static GlobalVariableRow For(
        GlobalVariableKind kind,
        IReadOnlyList<GlobalVariableEntry> entries,
        IReadOnlyList<MemberDto> members,
        DateOnly today,
        bool canEdit,
        bool historyOpen,
        bool takesFocus)
    {
        GlobalVariableEntry? current = entries.Where(entry => entry.CountsFrom <= today).MaxBy(entry => entry.CountsFrom);
        GlobalVariableEntry? next = entries.Where(entry => entry.CountsFrom > today).MinBy(entry => entry.CountsFrom);

        return new GlobalVariableRow(
            GlobalVariablePresentation.Slug(kind),
            GlobalVariablePresentation.Name(kind),
            GlobalVariablePresentation.Purpose(kind),
            current is null ? null : GlobalVariablePresentation.Figure(current.Value),
            MembersOf(current?.Value, members),
            current is null ? null : $"Since {GlobalVariablePresentation.Date(current.CountsFrom)}",
            next is null ? null : $"From {GlobalVariablePresentation.Date(next.CountsFrom)}: {GlobalVariablePresentation.Text(next.Value, members)}",
            canEdit ? GlobalVariableFormModel.AddUrl(kind) : null,
            current is null ? "Add" : "Change",
            entries.Count == 0 ? null : GlobalVariablesModel.Url(historyOpen ? null : kind),
            historyOpen && entries.Count > 0 ? [.. entries.Select(entry => GlobalVariableHistoryRow.For(entry, current, members, today, canEdit))] : null,
            takesFocus);
    }

    private static IReadOnlyList<GlobalVariableMember> MembersOf(GlobalVariable? value, IReadOnlyList<MemberDto> members) =>
        value?.Value is SalaryIncrease salary
            ? [.. members.Select(member => new GlobalVariableMember(member.DisplayName, GlobalVariablePresentation.Increases(salary, member.Id)))]
            : [];
}

/// <summary>
/// What a variable holds for one member.
/// </summary>
/// <param name="Name">The member.</param>
/// <param name="Value">The member's part of the value, or "None".</param>
public sealed record GlobalVariableMember(string Name, string Value);

/// <summary>
/// One value in a variable's history.
/// </summary>
/// <param name="Id">The value's ID.</param>
/// <param name="From">When it starts, such as "From 1 June 2027".</param>
/// <param name="Value">The value.</param>
/// <param name="State">"Now" or "Coming", or null for a value that has passed.</param>
/// <param name="StateTone">The colour of the state.</param>
/// <param name="Changed">Who changed it last, and when.</param>
/// <param name="EditUrl">Where the form that corrects it is, or null for someone who can only view.</param>
/// <param name="EditLabel">The edit button's accessible name, which says which value it is for.</param>
public sealed record GlobalVariableHistoryRow(Guid Id, string From, string Value, string? State, MnlTone StateTone, string Changed, string? EditUrl, string EditLabel)
{
    /// <summary>The id of the edit button, which keeps focus when the section is replaced.</summary>
    public string ButtonId => $"value-{Id:D}-edit";

    internal static GlobalVariableHistoryRow For(
        GlobalVariableEntry entry,
        GlobalVariableEntry? current,
        IReadOnlyList<MemberDto> members,
        DateOnly today,
        bool canEdit)
    {
        (string? state, MnlTone tone) = entry.CountsFrom > today ? ("Coming", MnlTone.Info)
            : entry == current ? ("Now", MnlTone.Success)
            : (null, MnlTone.Neutral);
        string who = members.FirstOrDefault(member => member.Id == entry.ChangedBy?.Value)?.DisplayName ?? "someone";
        string when = entry.ChangedAt is { } at ? $" on {GlobalVariablePresentation.Date(BudgetCalendar.Today(at))}" : string.Empty;

        return new GlobalVariableHistoryRow(
            entry.Id.Value,
            $"From {GlobalVariablePresentation.Date(entry.CountsFrom)}",
            GlobalVariablePresentation.Text(entry.Value, members),
            state,
            tone,
            $"Changed by {who}{when}",
            canEdit ? GlobalVariableFormModel.EditUrl(entry.Id) : null,
            $"Edit {GlobalVariablePresentation.Named(entry.Value)} from {GlobalVariablePresentation.Date(entry.CountsFrom)}");
    }
}

/// <summary>
/// The question before a value is removed: what is removed, and what counts afterwards.
/// </summary>
/// <param name="Question">What is removed.</param>
/// <param name="Afterwards">What counts once it is gone.</param>
/// <param name="Action">Where the removal posts.</param>
/// <param name="Version">The version to remove.</param>
/// <param name="Problem">Why an earlier attempt removed nothing, or null.</param>
public sealed record GlobalVariableRemoveModel(string Question, string Afterwards, string Action, uint Version, string? Problem)
{
    /// <summary>The question for a value.</summary>
    /// <param name="entry">The value.</param>
    /// <param name="history">Every value of the variable, the latest date first.</param>
    /// <param name="problem">Why an earlier attempt removed nothing, or null.</param>
    public static GlobalVariableRemoveModel For(GlobalVariableEntry entry, IReadOnlyList<GlobalVariableEntry> history, string? problem = null)
    {
        GlobalVariableEntry? before = history.FirstOrDefault(other => other.CountsFrom < entry.CountsFrom);
        GlobalVariableEntry? after = history.LastOrDefault(other => other.CountsFrom > entry.CountsFrom);
        string afterwards = (before, after) switch
        {
            ({ } earlier, _) => $"From then on, {GlobalVariablePresentation.Figure(earlier.Value) ?? $"the one from {GlobalVariablePresentation.Date(earlier.CountsFrom)}"} counts again.",
            (null, { } later) => $"Before {GlobalVariablePresentation.Date(later.CountsFrom)} there will be no value.",
            _ => "It is the only value, so there will be none."
        };

        return new GlobalVariableRemoveModel(
            $"Remove {GlobalVariablePresentation.Named(entry.Value)} from {GlobalVariablePresentation.Date(entry.CountsFrom)}?",
            afterwards,
            $"{GlobalVariableFormModel.Url(entry.Id)}/remove",
            entry.Version,
            problem);
    }
}
