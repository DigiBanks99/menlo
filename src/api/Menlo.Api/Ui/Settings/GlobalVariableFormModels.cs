using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using Microsoft.Extensions.Primitives;
using System.Globalization;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// What a person typed in the form of a global variable, or what the form starts with. A form uses only the fields of its
/// variable.
/// </summary>
/// <param name="CountsFrom">The date, as the form sends it.</param>
/// <param name="Version">The version that is corrected, or 0 for a new value.</param>
/// <param name="Percent">The percentage of a variable that is a single one.</param>
/// <param name="Increases">The increases of every member.</param>
/// <param name="AddTo">The member who gets another increase, when the person asked for a row.</param>
/// <param name="RemoveAt">The position of the increase to take out, when the person asked for that.</param>
internal sealed record GlobalVariableTyped(
    string CountsFrom,
    uint Version,
    string Percent,
    IReadOnlyList<SalaryIncreaseTyped> Increases,
    Guid? AddTo = null,
    int? RemoveAt = null)
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>Whether the person asked for another form, and not to save this one.</summary>
    public bool AsksForRows => AddTo is not null || RemoveAt is not null;

    /// <summary>Reads what a form sent.</summary>
    public static async Task<GlobalVariableTyped> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        IFormCollection form = await request.ReadFormAsync(cancellationToken);
        StringValues members = form[GlobalVariableFormModel.MemberField];
        StringValues months = form[GlobalVariableFormModel.MonthField];
        StringValues percents = form[GlobalVariableFormModel.IncreaseField];

        return new GlobalVariableTyped(
            form[GlobalVariableFormModel.CountsFromField].ToString(),
            uint.TryParse(form[GlobalVariableFormModel.VersionField], CultureInfo.InvariantCulture, out uint version) ? version : 0,
            form[GlobalVariableFormModel.PercentField].ToString(),
            [
                .. Enumerable.Range(0, Math.Min(members.Count, Math.Min(months.Count, percents.Count))).Select(at => new SalaryIncreaseTyped(
                    Guid.TryParse(members[at], out Guid member) ? member : Guid.Empty,
                    months[at] ?? string.Empty,
                    percents[at] ?? string.Empty))
            ],
            Guid.TryParse(form[GlobalVariableFormModel.AddField], out Guid addTo) ? addTo : null,
            int.TryParse(form[GlobalVariableFormModel.RemoveField], CultureInfo.InvariantCulture, out int removeAt) ? removeAt : null);
    }

    /// <summary>What a person would type for a value.</summary>
    /// <param name="value">The value, or null for an empty form.</param>
    /// <param name="countsFrom">The date it counts from.</param>
    /// <param name="version">The version that is corrected, or 0 for a new value.</param>
    public static GlobalVariableTyped For(GlobalVariable? value, DateOnly countsFrom, uint version = 0)
    {
        GlobalVariableTyped empty = new(countsFrom.ToString(DateFormat, CultureInfo.InvariantCulture), version, string.Empty, []);
        return value is not { } filled ? empty : filled switch
        {
            InterestRate rate => empty with { Percent = MoneyFormat.Editable(rate.Percent) },
            InflationRate rate => empty with { Percent = MoneyFormat.Editable(rate.Percent) },
            SalaryIncrease salary => empty with
            {
                Increases =
                [
                    .. salary.Increases.Select(increase => new SalaryIncreaseTyped(
                        increase.Member.Value,
                        increase.Month.ToString(CultureInfo.InvariantCulture),
                        MoneyFormat.Editable(increase.Percent)))
                ]
            }
        };
    }

    /// <summary>The date that was typed, or null with a message in the errors.</summary>
    public DateOnly? ReadDate(FormErrors errors)
    {
        if (DateOnly.TryParseExact(CountsFrom, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            return date;
        }

        errors.Add(GlobalVariableFormModel.CountsFromField, "Choose the date it counts from.");
        return null;
    }
}

/// <summary>
/// One increase as it was typed.
/// </summary>
/// <param name="Member">The member.</param>
/// <param name="Month">The number of the month, as the form sends it.</param>
/// <param name="Percent">The percentage.</param>
internal sealed record SalaryIncreaseTyped(Guid Member, string Month, string Percent);

/// <summary>
/// The form that adds a value to a variable, or corrects one.
/// </summary>
/// <param name="Name">The variable's name.</param>
/// <param name="Action">Where the form posts.</param>
/// <param name="Percent">The percentage, as typed.</param>
/// <param name="Salary">Every member's increases, for the salary increase, or null for a variable that is a single percentage.</param>
/// <param name="CountsFrom">The date, as the form sends it.</param>
/// <param name="Errors">What is wrong with what was typed.</param>
/// <param name="Version">The version that is corrected, or null for a new value.</param>
/// <param name="RemoveUrl">Where the question before a removal is, or null for a new value.</param>
public sealed record GlobalVariableFormModel(
    string Name,
    string Action,
    string Percent,
    SalaryIncreaseFields? Salary,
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

    /// <summary>The name of the hidden field with the member of an increase. Each increase sends one.</summary>
    public const string MemberField = "member";

    /// <summary>The name of the field with the month of an increase. Each increase sends one.</summary>
    public const string MonthField = "month";

    /// <summary>The name of the field with the percentage of an increase. Each increase sends one.</summary>
    public const string IncreaseField = "increase";

    /// <summary>What the button that adds an increase sends: the member.</summary>
    public const string AddField = "addTo";

    /// <summary>What the button that takes an increase out sends: its position.</summary>
    public const string RemoveField = "removeAt";

    /// <summary>The address of the form that adds a value to a variable.</summary>
    public static string AddUrl(GlobalVariableKind kind) => $"{Url(kind)}/new";

    /// <summary>The address of the form that corrects a value.</summary>
    public static string EditUrl(GlobalVariableValueId id) => $"{Url(id)}/edit";

    /// <summary>The form that adds a value.</summary>
    internal static GlobalVariableFormModel Add(GlobalVariableKind kind, GlobalVariableTyped typed, IReadOnlyList<MemberDto> members)
    {
        FormErrors errors = new();
        return new(GlobalVariablePresentation.Name(kind), $"{Url(kind)}/values", typed.Percent, SalaryOf(kind, typed, members, errors), typed.CountsFrom, errors);
    }

    /// <summary>The form that corrects a value.</summary>
    internal static GlobalVariableFormModel Edit(GlobalVariableEntry entry, GlobalVariableTyped typed, IReadOnlyList<MemberDto> members)
    {
        FormErrors errors = new();
        return new(
            GlobalVariablePresentation.Name(entry.Value.Kind),
            Url(entry.Id),
            typed.Percent,
            SalaryOf(entry.Value.Kind, typed, members, errors),
            typed.CountsFrom,
            errors,
            typed.Version,
            $"{EditUrl(entry.Id)}?remove=true");
    }

    /// <summary>Reads the value that was typed, and records what is wrong with it in <see cref="Errors"/>.</summary>
    /// <returns>The value and the date it counts from, or null when something is wrong.</returns>
    internal (GlobalVariable Value, DateOnly CountsFrom)? Read(GlobalVariableKind kind, GlobalVariableTyped typed)
    {
        // No arm for a number that isn't a kind: CS8509 then makes a new kind without an arm an error
#pragma warning disable CS8524
        GlobalVariable? value = kind switch
        {
            GlobalVariableKind.InterestRate => ReadPercentage(percent => InterestRate.Create(percent).Map(rate => (GlobalVariable)rate)),
            GlobalVariableKind.InflationRate => ReadPercentage(percent => InflationRate.Create(percent).Map(rate => (GlobalVariable)rate)),
            GlobalVariableKind.SalaryIncrease => Salary!.Read()
        };
#pragma warning restore CS8524
        DateOnly? date = typed.ReadDate(Errors);

        return value is { } read && date is { } countsFrom ? (read, countsFrom) : null;
    }

    internal static string Url(GlobalVariableValueId id) => $"{SettingsSections.GlobalVariables}/values/{id.Value:D}";

    private static string Url(GlobalVariableKind kind) => $"{SettingsSections.GlobalVariables}/{GlobalVariablePresentation.Slug(kind)}";

    private static SalaryIncreaseFields? SalaryOf(
        GlobalVariableKind kind,
        GlobalVariableTyped typed,
        IReadOnlyList<MemberDto> members,
        FormErrors errors) =>
        kind == GlobalVariableKind.SalaryIncrease ? SalaryIncreaseFields.For(typed, members, errors) : null;

    private GlobalVariable? ReadPercentage(Func<decimal, Result<GlobalVariable, GlobalVariableError>> create)
    {
        if (!GlobalVariablePresentation.TryParsePercentage(Percent, out decimal percent))
        {
            Errors.Add(PercentField, "Enter a percentage, such as 10.25.");
            return null;
        }

        Result<GlobalVariable, GlobalVariableError> value = create(percent);
        if (value.IsSuccess)
        {
            return value.Value;
        }

        Errors.Add(PercentField, value.Error.Message);
        return null;
    }
}

/// <summary>
/// The increases of every member in the form of the salary increase.
/// </summary>
/// <param name="Members">The members, each with their increases.</param>
/// <param name="Unknown">The increases of someone who isn't a member. The form can't show them, and saving refuses them.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Added">The position of the increase that was just added, or null.</param>
/// <param name="RemovedFrom">The member who just lost an increase, or null.</param>
public sealed record SalaryIncreaseFields(
    IReadOnlyList<SalaryIncreaseMember> Members,
    IReadOnlyList<SalaryIncreaseRow> Unknown,
    FormErrors Errors,
    int? Added,
    Guid? RemovedFrom)
{
    /// <summary>The months to choose from.</summary>
    public static IReadOnlyList<MnlOption> Months { get; } =
    [
        .. Enumerable.Range(1, 12).Select(month => new MnlOption(month.ToString(CultureInfo.InvariantCulture), GlobalVariablePresentation.Month(month)))
    ];

    private IEnumerable<SalaryIncreaseRow> Rows => Members.SelectMany(member => member.Rows);

    /// <summary>The fields for what was typed, with an increase added or taken out when the person asked for that.</summary>
    internal static SalaryIncreaseFields For(GlobalVariableTyped typed, IReadOnlyList<MemberDto> members, FormErrors errors)
    {
        List<SalaryIncreaseTyped> increases = [.. typed.Increases];
        Guid? removedFrom = null;
        if (typed.RemoveAt is { } removeAt && removeAt >= 0 && removeAt < increases.Count)
        {
            removedFrom = increases[removeAt].Member;
            increases.RemoveAt(removeAt);
        }

        SalaryIncreaseTyped? added = null;
        if (typed.AddTo is { } addTo && NextMonth(increases, addTo) is { } month)
        {
            added = new SalaryIncreaseTyped(addTo, month, string.Empty);
            increases.Add(added);
        }

        // The form sends the increases in the order it shows them, so their positions are counted in that order
        int at = 0;
        int? addedAt = null;
        List<SalaryIncreaseMember> shown = [];
        foreach (MemberDto member in members)
        {
            List<SalaryIncreaseRow> rows = [];
            foreach (SalaryIncreaseTyped increase in increases.Where(increase => increase.Member == member.Id))
            {
                addedAt = ReferenceEquals(increase, added) ? at : addedAt;
                rows.Add(new SalaryIncreaseRow(at++, increase.Member, increase.Month, increase.Percent));
            }

            shown.Add(new SalaryIncreaseMember(member.Id, member.DisplayName, rows));
        }

        return new SalaryIncreaseFields(
            shown,
            [
                .. increases
                    .Where(increase => members.All(member => member.Id != increase.Member))
                    .Select(increase => new SalaryIncreaseRow(at++, increase.Member, increase.Month, increase.Percent))
            ],
            errors,
            addedAt,
            removedFrom);
    }

    /// <summary>What is wrong with an increase, or null.</summary>
    public string? ErrorOf(SalaryIncreaseRow row) => Errors.For(row.Field);

    /// <summary>
    /// Whether an increase takes focus: the one just added, or the first with something wrong. A form that was just opened
    /// starts at its first increase.
    /// </summary>
    public bool TakesFocus(SalaryIncreaseRow row)
    {
        if (RemovedFrom is not null || Added is not null)
        {
            return row.Position == Added;
        }

        SalaryIncreaseRow? wrong = Rows.FirstOrDefault(other => ErrorOf(other) is not null);
        return row == (wrong ?? Rows.First());
    }

    /// <summary>Whether a member's button takes focus: they just lost an increase, or nobody has one.</summary>
    public bool TakesFocus(SalaryIncreaseMember member) =>
        RemovedFrom is { } removedFrom ? member.Id == removedFrom : !Rows.Any() && member == Members[0];

    /// <summary>Reads the salary increase that was typed, and records what is wrong with it in <see cref="Errors"/>.</summary>
    internal GlobalVariable? Read()
    {
        List<(SalaryIncreaseRow Row, MonthlyIncrease Increase)> read = [];
        foreach (SalaryIncreaseRow row in Rows.Concat(Unknown))
        {
            if (!GlobalVariablePresentation.TryParsePercentage(row.Percent, out decimal percent))
            {
                Errors.Add(row.Field, "Enter a percentage, such as 5.");
                continue;
            }

            int month = int.TryParse(row.Month, CultureInfo.InvariantCulture, out int typed) ? typed : 0;
            Result<MonthlyIncrease, GlobalVariableError> increase = MonthlyIncrease.Create(new UserId(row.Member), month, percent);
            if (increase.IsFailure)
            {
                Errors.Add(row.Field, increase.Error.Message);
                continue;
            }

            read.Add((row, increase.Value));
        }

        if (!Errors.IsValid)
        {
            return null;
        }

        Result<SalaryIncrease, GlobalVariableError> salary = SalaryIncrease.Create([.. read.Select(row => row.Increase)]);
        if (salary.IsSuccess)
        {
            return salary.Value;
        }

        if (salary.Error is MonthTwiceError twice)
        {
            Errors.Add(read.Last(row => row.Increase.Member == twice.Member && row.Increase.Month == twice.Month).Row.Field, twice.Message);
        }
        else
        {
            Errors.AddForm(salary.Error.Message);
        }

        return null;
    }

    // The first month without an increase, or null when the member has one in every month
    private static string? NextMonth(IReadOnlyList<SalaryIncreaseTyped> increases, Guid member) =>
        Months.FirstOrDefault(month => !increases.Any(increase => increase.Member == member && increase.Month == month.Value))?.Value;
}

/// <summary>
/// One member in the form of the salary increase.
/// </summary>
/// <param name="Id">The member's ID.</param>
/// <param name="Name">The member's name.</param>
/// <param name="Rows">The member's increases.</param>
public sealed record SalaryIncreaseMember(Guid Id, string Name, IReadOnlyList<SalaryIncreaseRow> Rows)
{
    /// <summary>Whether there is a month left for another increase.</summary>
    public bool CanAdd => Rows.Count < 12;

    /// <summary>The accessible name of the button that adds an increase.</summary>
    public string AddLabel => $"Add an increase for {Name}";
}

/// <summary>
/// One increase in the form of the salary increase.
/// </summary>
/// <param name="Position">Its position in the form, from 0.</param>
/// <param name="Member">The member.</param>
/// <param name="Month">The number of the month, as typed.</param>
/// <param name="Percent">The percentage, as typed.</param>
public sealed record SalaryIncreaseRow(int Position, Guid Member, string Month, string Percent)
{
    /// <summary>The id of the percentage, and the name its error is kept by.</summary>
    public string Field => $"increase-{Position}";

    /// <summary>The id of the month.</summary>
    public string MonthId => $"month-{Position}";
}
