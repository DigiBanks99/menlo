using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Components;
using System.Globalization;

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
/// <param name="Value">Today's value, or null when there is none.</param>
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
            current is null ? null : GlobalVariablePresentation.Text(current.Value),
            current is null ? null : $"Since {GlobalVariablePresentation.Date(current.CountsFrom)}",
            next is null ? null : $"From {GlobalVariablePresentation.Date(next.CountsFrom)}: {GlobalVariablePresentation.Text(next.Value)}",
            canEdit ? GlobalVariableFormModel.AddUrl(kind) : null,
            current is null ? "Add" : "Change",
            entries.Count == 0 ? null : GlobalVariablesModel.Url(historyOpen ? null : kind),
            historyOpen && entries.Count > 0 ? [.. entries.Select(entry => GlobalVariableHistoryRow.For(entry, current, members, today, canEdit))] : null,
            takesFocus);
    }
}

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
            GlobalVariablePresentation.Text(entry.Value),
            state,
            tone,
            $"Changed by {who}{when}",
            canEdit ? GlobalVariableFormModel.EditUrl(entry.Id) : null,
            $"Edit {GlobalVariablePresentation.Text(entry.Value)} from {GlobalVariablePresentation.Date(entry.CountsFrom)}");
    }
}

/// <summary>
/// The form that adds a value to a variable, or corrects one.
/// </summary>
/// <param name="Name">The variable's name.</param>
/// <param name="Action">Where the form posts.</param>
/// <param name="Percent">The percentage, as typed.</param>
/// <param name="CountsFrom">The date, as the form sends it.</param>
/// <param name="Errors">What is wrong with what was typed.</param>
/// <param name="Version">The version that is corrected, or null for a new value.</param>
/// <param name="RemoveUrl">Where the question before a removal is, or null for a new value.</param>
public sealed record GlobalVariableFormModel(
    string Name,
    string Action,
    string Percent,
    string CountsFrom,
    FormErrors Errors,
    uint? Version = null,
    string? RemoveUrl = null)
{
    /// <summary>The name of the percentage's field.</summary>
    public const string PercentField = "percent";

    /// <summary>The name of the date's field.</summary>
    public const string CountsFromField = "countsFrom";

    /// <summary>The name of the hidden field with the version.</summary>
    public const string VersionField = "version";

    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>The address of the form that adds a value to a variable.</summary>
    public static string AddUrl(GlobalVariableKind kind) => $"{Url(kind)}/new";

    /// <summary>The address of the form that corrects a value.</summary>
    public static string EditUrl(GlobalVariableValueId id) => $"{Url(id)}/edit";

    /// <summary>An empty form, with the date on the first of next month.</summary>
    /// <param name="kind">The variable.</param>
    /// <param name="currentMonth">The first day of the current month in South Africa.</param>
    public static GlobalVariableFormModel Empty(GlobalVariableKind kind, DateOnly currentMonth) =>
        Typed(kind, string.Empty, Field(currentMonth.AddMonths(1)));

    /// <summary>The form that adds a value, with what was typed.</summary>
    public static GlobalVariableFormModel Typed(GlobalVariableKind kind, string? percent, string? countsFrom) =>
        new(GlobalVariablePresentation.Name(kind), $"{Url(kind)}/values", percent ?? string.Empty, countsFrom ?? string.Empty, new FormErrors());

    /// <summary>The form that corrects a value, filled in with it.</summary>
    public static GlobalVariableFormModel Edit(GlobalVariableEntry entry) =>
        EditTyped(entry, entry.Version, GlobalVariablePresentation.Editable(entry.Value), Field(entry.CountsFrom));

    /// <summary>The form that corrects a value, with what was typed.</summary>
    public static GlobalVariableFormModel EditTyped(GlobalVariableEntry entry, uint version, string? percent, string? countsFrom) =>
        new(
            GlobalVariablePresentation.Name(entry.Value.Kind),
            Url(entry.Id),
            percent ?? string.Empty,
            countsFrom ?? string.Empty,
            new FormErrors(),
            version,
            $"{EditUrl(entry.Id)}?remove=true");

    /// <summary>Reads what was typed, and records what couldn't be read in <see cref="Errors"/>.</summary>
    /// <returns>The percentage and the date, which only count while there are no errors.</returns>
    public (decimal Percent, DateOnly CountsFrom) Read()
    {
        if (!GlobalVariablePresentation.TryParsePercentage(Percent, out decimal percent))
        {
            Errors.Add(PercentField, "Enter a percentage, such as 10.25.");
        }

        if (!DateOnly.TryParseExact(CountsFrom, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly countsFrom))
        {
            Errors.Add(CountsFromField, "Choose the date it counts from.");
        }

        return (percent, countsFrom);
    }

    internal static string Url(GlobalVariableValueId id) => $"{SettingsSections.GlobalVariables}/values/{id.Value:D}";

    private static string Url(GlobalVariableKind kind) => $"{SettingsSections.GlobalVariables}/{GlobalVariablePresentation.Slug(kind)}";

    private static string Field(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);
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
            ({ } earlier, _) => $"From then on, {GlobalVariablePresentation.Text(earlier.Value)} counts again.",
            (null, { } later) => $"Before {GlobalVariablePresentation.Date(later.CountsFrom)} there will be no value.",
            _ => "It is the only value, so there will be none."
        };

        return new GlobalVariableRemoveModel(
            $"Remove {GlobalVariablePresentation.Text(entry.Value)} from {GlobalVariablePresentation.Date(entry.CountsFrom)}?",
            afterwards,
            $"{GlobalVariableFormModel.Url(entry.Id)}/remove",
            entry.Version,
            problem);
    }
}
