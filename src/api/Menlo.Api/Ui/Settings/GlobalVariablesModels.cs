using Menlo.Api.Ui.Shared;
using Menlo.Lib.GlobalVariables.Entities;
using Menlo.Lib.GlobalVariables.Enums;
using System.Globalization;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// The global variables section of Settings.
/// </summary>
/// <param name="Variables">Every variable, in the order shown.</param>
public sealed record GlobalVariablesModel(IReadOnlyList<GlobalVariableRow> Variables)
{
    /// <summary>The id of the section, which a saved value replaces.</summary>
    public const string Id = "global-variables";

    /// <summary>The section on a day.</summary>
    /// <param name="values">Every value of every variable.</param>
    /// <param name="today">Today's date in South Africa.</param>
    /// <param name="canEdit">Whether the person may add a value.</param>
    public static GlobalVariablesModel For(IReadOnlyList<GlobalVariableValue> values, DateOnly today, bool canEdit) =>
        new([.. GlobalVariablePresentation.Kinds.Select(kind => GlobalVariableRow.For(kind, values, today, canEdit))]);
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
public sealed record GlobalVariableRow(
    string Slug,
    string Name,
    string Purpose,
    string? Value,
    string? Since,
    string? Coming,
    string? FormUrl,
    string Action)
{
    /// <summary>The id of the button, which keeps focus when the section is replaced.</summary>
    public string ButtonId => $"{Slug}-change";

    /// <summary>The button's accessible name, which says which variable it is for.</summary>
    public string ActionLabel => $"{Action} the {Name.ToLowerInvariant()}";

    internal static GlobalVariableRow For(
        GlobalVariableKind kind,
        IReadOnlyList<GlobalVariableValue> values,
        DateOnly today,
        bool canEdit)
    {
        GlobalVariableValue? current = values.Where(value => value.Kind == kind && value.CountsFrom <= today).MaxBy(value => value.CountsFrom);
        GlobalVariableValue? next = values.Where(value => value.Kind == kind && value.CountsFrom > today).MinBy(value => value.CountsFrom);

        return new GlobalVariableRow(
            GlobalVariablePresentation.Slug(kind),
            GlobalVariablePresentation.Name(kind),
            GlobalVariablePresentation.Purpose(kind),
            current is null ? null : GlobalVariablePresentation.Text(current.Value),
            current is null ? null : $"Since {GlobalVariablePresentation.Date(current.CountsFrom)}",
            next is null ? null : $"From {GlobalVariablePresentation.Date(next.CountsFrom)}: {GlobalVariablePresentation.Text(next.Value)}",
            canEdit ? GlobalVariableFormModel.FormUrl(kind) : null,
            current is null ? "Add" : "Change");
    }
}

/// <summary>
/// The form that adds a value to a variable.
/// </summary>
/// <param name="Name">The variable's name.</param>
/// <param name="Action">Where the form posts.</param>
/// <param name="Percent">The percentage, as typed.</param>
/// <param name="CountsFrom">The date, as the form sends it.</param>
/// <param name="Errors">What is wrong with what was typed.</param>
public sealed record GlobalVariableFormModel(string Name, string Action, string Percent, string CountsFrom, FormErrors Errors)
{
    /// <summary>The name of the percentage's field.</summary>
    public const string PercentField = "percent";

    /// <summary>The name of the date's field.</summary>
    public const string CountsFromField = "countsFrom";

    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>The address of a variable's form.</summary>
    public static string FormUrl(GlobalVariableKind kind) => $"{Url(kind)}/new";

    /// <summary>An empty form, with the date on the first of next month.</summary>
    /// <param name="kind">The variable.</param>
    /// <param name="currentMonth">The first day of the current month in South Africa.</param>
    public static GlobalVariableFormModel Empty(GlobalVariableKind kind, DateOnly currentMonth) =>
        Typed(kind, string.Empty, currentMonth.AddMonths(1).ToString(DateFormat, CultureInfo.InvariantCulture));

    /// <summary>The form with what was typed.</summary>
    public static GlobalVariableFormModel Typed(GlobalVariableKind kind, string? percent, string? countsFrom) =>
        new(GlobalVariablePresentation.Name(kind), $"{Url(kind)}/values", percent ?? string.Empty, countsFrom ?? string.Empty, new FormErrors());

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

    private static string Url(GlobalVariableKind kind) => $"{SettingsSections.GlobalVariables}/{GlobalVariablePresentation.Slug(kind)}";
}
