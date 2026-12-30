using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// The form that adds a value to a variable, or corrects one.
/// </summary>
/// <param name="Name">The variable's name.</param>
/// <param name="Action">Where the form posts.</param>
/// <param name="Input">The variable's own fields.</param>
/// <param name="CountsFrom">The date, as the form sends it.</param>
/// <param name="Members">The household's members, for a variable that has something for each of them.</param>
/// <param name="Version">The version that is corrected, or null for a new value.</param>
/// <param name="RemoveUrl">Where the question before a removal is, or null for a new value.</param>
public sealed record GlobalVariableFormModel(
    string Name,
    string Action,
    GlobalVariableInput Input,
    string CountsFrom,
    IReadOnlyList<MemberDto> Members,
    uint? Version = null,
    string? RemoveUrl = null)
{
    /// <summary>The name of the date's field.</summary>
    public const string CountsFromField = "countsFrom";

    /// <summary>The name of the hidden field with the version.</summary>
    public const string VersionField = "version";

    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>What is wrong with what was typed.</summary>
    public FormErrors Errors { get; } = new();

    /// <summary>A date as the form sends it.</summary>
    internal static string Field(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>The form that adds a value.</summary>
    internal static GlobalVariableFormModel Add(GlobalVariableUi variable, GlobalVariableInput input, string countsFrom, IReadOnlyList<MemberDto> members) =>
        new(variable.Name, $"{Url(variable)}/values", input, countsFrom, members);

    /// <summary>The form that corrects a value.</summary>
    internal static GlobalVariableFormModel Edit(
        GlobalVariableEntry entry,
        GlobalVariableInput input,
        string countsFrom,
        uint version,
        IReadOnlyList<MemberDto> members) =>
        new(GlobalVariableUi.Of(entry.Value).Name, Url(entry.Id), input, countsFrom, members, version, $"{EditUrl(entry.Id)}?remove=true");

    /// <summary>Makes the value that was typed, and records what is wrong in <see cref="Errors"/>.</summary>
    /// <returns>The value and the date it counts from, or null when something is wrong.</returns>
    internal (GlobalVariable Value, DateOnly CountsFrom)? Read()
    {
        GlobalVariable? value = Input.ToValue(Errors);
        if (!DateOnly.TryParseExact(CountsFrom, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly countsFrom))
        {
            Errors.Add(CountsFromField, "Choose the date it counts from.");
            return null;
        }

        return value is { } read ? (read, countsFrom) : null;
    }

    /// <summary>The address of the form that adds a value to a variable.</summary>
    internal static string AddUrl(GlobalVariableUi variable) => $"{Url(variable)}/new";

    /// <summary>The address of the form that corrects a value.</summary>
    internal static string EditUrl(GlobalVariableValueId id) => $"{Url(id)}/edit";

    internal static string Url(GlobalVariableValueId id) => $"{SettingsSections.GlobalVariables}/values/{id.Value:D}";

    private static string Url(GlobalVariableUi variable) => $"{SettingsSections.GlobalVariables}/{variable.Slug}";
}

/// <summary>
/// The increases of every member, as the form of the salary increase shows them.
/// </summary>
/// <param name="Members">The members, each with their increases.</param>
public sealed record SalaryIncreaseFields(IReadOnlyList<SalaryIncreaseMember> Members)
{
    /// <summary>The months to choose from.</summary>
    public static IReadOnlyList<MnlOption> Months { get; } =
    [
        .. Enumerable.Range(1, 12).Select(month => new MnlOption(month.ToString(CultureInfo.InvariantCulture), GlobalVariablePresentation.Month(month)))
    ];

    /// <summary>
    /// Lays the increases out by member. Focus goes to what was just added, or to the member who just lost an increase.
    /// Otherwise it goes to the first increase with something wrong, or the first one there is.
    /// </summary>
    /// <param name="input">The increases. One for someone who isn't a member is left out, and saving refuses it.</param>
    /// <param name="members">The household's members.</param>
    /// <param name="errors">What is wrong with the form.</param>
    public static SalaryIncreaseFields For(SalaryIncreaseInput input, IReadOnlyList<MemberDto> members, FormErrors errors)
    {
        MonthlyIncreaseInput[] shown =
        [
            .. members.SelectMany(member => input.Increases.Where(increase => increase.Member.Value == member.Id))
        ];
        int? focused = input.RemovedFrom is not null
            ? null
            : input.Added ?? (shown.FirstOrDefault(increase => errors.Has(increase.PercentField)) ?? shown.FirstOrDefault())?.Position;
        Guid? focusedMember = input.RemovedFrom?.Value ?? (shown.Length == 0 ? members.FirstOrDefault()?.Id : null);

        return new SalaryIncreaseFields(
        [
            .. members.Select(member => new SalaryIncreaseMember(
                member.Id,
                member.DisplayName,
                [
                    .. shown
                        .Where(increase => increase.Member == new UserId(member.Id))
                        .Select(increase => new SalaryIncreaseRow(increase, errors.For(increase.PercentField), increase.Position == focused))
                ],
                member.Id == focusedMember))
        ]);
    }
}

/// <summary>
/// One member in the form of the salary increase.
/// </summary>
/// <param name="Id">The member's ID.</param>
/// <param name="Name">The member's name.</param>
/// <param name="Rows">The member's increases.</param>
/// <param name="TakesFocus">Whether the button that adds an increase takes focus.</param>
public sealed record SalaryIncreaseMember(Guid Id, string Name, IReadOnlyList<SalaryIncreaseRow> Rows, bool TakesFocus)
{
    /// <summary>Whether there is a month left for another increase.</summary>
    public bool CanAdd => Rows.Count < 12;

    /// <summary>The accessible name of the button that adds an increase.</summary>
    public string AddLabel => $"Add an increase for {Name}";
}

/// <summary>
/// One increase in the form of the salary increase.
/// </summary>
/// <param name="Input">Its fields.</param>
/// <param name="Error">What is wrong with it, or null.</param>
/// <param name="TakesFocus">Whether its month takes focus.</param>
public sealed record SalaryIncreaseRow(MonthlyIncreaseInput Input, string? Error, bool TakesFocus)
{
    /// <summary>The id of the month.</summary>
    public string MonthId => $"month-{Input.Position}";

    /// <summary>The id of the percentage.</summary>
    public string PercentId => $"increase-{Input.Position}";

    /// <summary>The month's value in the list to choose from.</summary>
    public string Month => Input.Month.ToString(CultureInfo.InvariantCulture);
}
