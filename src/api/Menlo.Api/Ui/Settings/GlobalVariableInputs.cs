using CSharpFunctionalExtensions;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// The fields of one global variable in the form. Each type in <see cref="GlobalVariable"/> has one that holds the same
/// things, with text only for what a person types, and that makes the value from them.
/// </summary>
public abstract record GlobalVariableInput
{
    /// <summary>The fields filled in with a value.</summary>
    internal static GlobalVariableInput For(GlobalVariable value) => value switch
    {
        InterestRate rate => new InterestRateInput(MoneyFormat.Editable(rate.Percent)),
        InflationRate rate => new InflationRateInput(MoneyFormat.Editable(rate.Percent)),
        SalaryIncrease salary => SalaryIncreaseInput.For(salary)
    };

    /// <summary>Makes the value, or records what is wrong with the fields.</summary>
    /// <returns>The value, or null when something is wrong.</returns>
    internal abstract GlobalVariable? ToValue(FormErrors errors);

    /// <summary>The fields that the person asked for with a button instead of saving, or null when they are saving.</summary>
    internal virtual GlobalVariableInput? Asked() => null;
}

/// <summary>
/// The field of a variable that is a single percentage.
/// </summary>
/// <param name="Percent">The percentage, as typed.</param>
public abstract record PercentageInput(string Percent) : GlobalVariableInput
{
    /// <summary>The name of the percentage's field.</summary>
    public const string PercentField = "percent";

    internal static string PercentOf(IFormCollection form) => form[PercentField].ToString();

    /// <summary>Makes the value from a percentage, by its own rules.</summary>
    private protected abstract Result<GlobalVariable, GlobalVariableError> Create(decimal percent);

    internal sealed override GlobalVariable? ToValue(FormErrors errors)
    {
        if (!GlobalVariablePresentation.TryParsePercentage(Percent, out decimal percent))
        {
            errors.Add(PercentField, "Enter a percentage, such as 10.25.");
            return null;
        }

        Result<GlobalVariable, GlobalVariableError> value = Create(percent);
        if (value.IsSuccess)
        {
            return value.Value;
        }

        errors.Add(PercentField, value.Error.Message);
        return null;
    }
}

/// <summary>The field of an <see cref="InterestRate"/>.</summary>
/// <param name="Percent">The percentage, as typed.</param>
public sealed record InterestRateInput(string Percent) : PercentageInput(Percent)
{
    private protected override Result<GlobalVariable, GlobalVariableError> Create(decimal percent) =>
        InterestRate.Create(percent).Map(rate => (GlobalVariable)rate);
}

/// <summary>The field of an <see cref="InflationRate"/>.</summary>
/// <param name="Percent">The percentage, as typed.</param>
public sealed record InflationRateInput(string Percent) : PercentageInput(Percent)
{
    private protected override Result<GlobalVariable, GlobalVariableError> Create(decimal percent) =>
        InflationRate.Create(percent).Map(rate => (GlobalVariable)rate);
}

/// <summary>
/// The fields of a <see cref="SalaryIncrease"/>: every member's increases. The form sends each increase's fields under one
/// name, such as <c>increases[2].month</c>, so they stay together.
/// </summary>
/// <param name="Increases">The increases.</param>
/// <param name="AddTo">The member who gets another increase, when the person asked for one.</param>
/// <param name="RemoveAt">The position of the increase to take out, when the person asked for that.</param>
/// <param name="Added">The position of the increase that was just added, or null.</param>
/// <param name="RemovedFrom">The member who just lost an increase, or null.</param>
public sealed record SalaryIncreaseInput(
    IReadOnlyList<MonthlyIncreaseInput> Increases,
    UserId? AddTo = null,
    int? RemoveAt = null,
    int? Added = null,
    UserId? RemovedFrom = null) : GlobalVariableInput
{
    /// <summary>What the button that adds an increase sends: the member.</summary>
    public const string AddField = "addTo";

    /// <summary>What the button that takes an increase out sends: its position.</summary>
    public const string RemoveField = "removeAt";

    internal static SalaryIncreaseInput For(SalaryIncrease salary) =>
        new([
            .. salary.Increases.Select((increase, position) =>
                new MonthlyIncreaseInput(position, increase.Member, increase.Month, MoneyFormat.Editable(increase.Percent)))
        ]);

    internal static SalaryIncreaseInput Read(IFormCollection form) => new(
        [
            .. form.Keys
                .Select(MonthlyIncreaseInput.PositionOf)
                .OfType<int>()
                .Distinct()
                .Order()
                .Select(position => MonthlyIncreaseInput.Read(form, position))
        ],
        Guid.TryParse(form[AddField], out Guid member) ? new UserId(member) : null,
        int.TryParse(form[RemoveField], NumberStyles.None, CultureInfo.InvariantCulture, out int removeAt) ? removeAt : null);

    /// <summary>The increases with one more or one less, which saves nothing.</summary>
    internal override GlobalVariableInput? Asked()
    {
        if (RemoveAt is { } removeAt)
        {
            return new SalaryIncreaseInput(
                [.. Increases.Where(increase => increase.Position != removeAt)],
                RemovedFrom: Increases.FirstOrDefault(increase => increase.Position == removeAt)?.Member);
        }

        if (AddTo is not { } member)
        {
            return null;
        }

        // The first month without an increase. A member who has one in every month gets no more.
        int month = Enumerable.Range(1, 12).FirstOrDefault(month => !Increases.Any(increase => increase.Member == member && increase.Month == month));
        if (month == 0)
        {
            return new SalaryIncreaseInput(Increases);
        }

        int position = Increases.Count == 0 ? 0 : Increases.Max(increase => increase.Position) + 1;
        return new SalaryIncreaseInput([.. Increases, new MonthlyIncreaseInput(position, member, month, string.Empty)], Added: position);
    }

    internal override GlobalVariable? ToValue(FormErrors errors)
    {
        MonthlyIncrease?[] read = [.. Increases.Select(increase => increase.ToIncrease(errors))];
        MonthlyIncrease[] increases = [.. read.OfType<MonthlyIncrease>()];
        if (increases.Length < read.Length)
        {
            return null;
        }

        Result<SalaryIncrease, GlobalVariableError> salary = SalaryIncrease.Create(increases);
        if (salary.IsSuccess)
        {
            return salary.Value;
        }

        if (salary.Error is MonthTwiceError twice)
        {
            errors.Add(Increases.Last(increase => increase.Member == twice.Member && increase.Month == twice.Month).PercentField, twice.Message);
        }
        else
        {
            errors.AddForm(salary.Error.Message);
        }

        return null;
    }
}

/// <summary>
/// The fields of a <see cref="MonthlyIncrease"/>.
/// </summary>
/// <param name="Position">Its position in the form. It stays the same while others are added and taken out.</param>
/// <param name="Member">The member.</param>
/// <param name="Month">The month, from 1 to 12, or 0 when the form sent none.</param>
/// <param name="Percent">The percentage, as typed.</param>
public sealed record MonthlyIncreaseInput(int Position, UserId Member, int Month, string Percent)
{
    private const string Prefix = "increases[";

    /// <summary>The name of the field with the member.</summary>
    public string MemberField => Name(Position, "member");

    /// <summary>The name of the field with the month.</summary>
    public string MonthField => Name(Position, "month");

    /// <summary>The name of the field with the percentage. What is wrong with the increase is kept by it too.</summary>
    public string PercentField => Name(Position, "percent");

    /// <summary>The position in the name of a field, or null for a field that isn't an increase's.</summary>
    internal static int? PositionOf(string field) =>
        field.StartsWith(Prefix, StringComparison.Ordinal)
        && field.IndexOf(']', StringComparison.Ordinal) is var end and > 0
        && int.TryParse(field.AsSpan(Prefix.Length, end - Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int position)
            ? position
            : null;

    internal static MonthlyIncreaseInput Read(IFormCollection form, int position) => new(
        position,
        new UserId(Guid.TryParse(form[Name(position, "member")], out Guid member) ? member : Guid.Empty),
        int.TryParse(form[Name(position, "month")], NumberStyles.None, CultureInfo.InvariantCulture, out int month) ? month : 0,
        form[Name(position, "percent")].ToString());

    internal MonthlyIncrease? ToIncrease(FormErrors errors)
    {
        if (!GlobalVariablePresentation.TryParsePercentage(Percent, out decimal percent))
        {
            errors.Add(PercentField, "Enter a percentage, such as 5.");
            return null;
        }

        Result<MonthlyIncrease, GlobalVariableError> increase = MonthlyIncrease.Create(Member, Month, percent);
        if (increase.IsSuccess)
        {
            return increase.Value;
        }

        errors.Add(PercentField, increase.Error.Message);
        return null;
    }

    private static string Name(int position, string field) => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{position}].{field}");
}
