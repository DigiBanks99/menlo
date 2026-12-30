using Menlo.Api.Budget;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// How the global variables are named, written and read in Settings.
/// </summary>
internal static class GlobalVariablePresentation
{
    /// <summary>Every variable, in the order shown.</summary>
    public static IReadOnlyList<GlobalVariableKind> Kinds { get; } = Enum.GetValues<GlobalVariableKind>();

    // No arm for a number that isn't a kind: CS8509 then makes a new kind without an arm an error
#pragma warning disable CS8524
    /// <summary>The variable's name in an address.</summary>
    public static string Slug(GlobalVariableKind kind) => kind switch
    {
        GlobalVariableKind.InterestRate => "interest-rate",
        GlobalVariableKind.InflationRate => "inflation-rate",
        GlobalVariableKind.SalaryIncrease => "salary-increase"
    };

    /// <summary>The variable's name.</summary>
    public static string Name(GlobalVariableKind kind) => kind switch
    {
        GlobalVariableKind.InterestRate => "Interest rate",
        GlobalVariableKind.InflationRate => "Inflation rate",
        GlobalVariableKind.SalaryIncrease => "Salary increase"
    };

    /// <summary>One line on what the variable is for.</summary>
    public static string Purpose(GlobalVariableKind kind) => kind switch
    {
        GlobalVariableKind.InterestRate => "What the bank charges on the home loan.",
        GlobalVariableKind.InflationRate => "How much prices went up by in a year.",
        GlobalVariableKind.SalaryIncrease => "The months in which each member's salary goes up, and by how much."
    };

    /// <summary>
    /// The date the form that adds a value starts with: the first of next month, or of next year when the value is for
    /// whole years.
    /// </summary>
    /// <param name="kind">The variable.</param>
    /// <param name="today">Today in South Africa.</param>
    public static DateOnly SuggestedDate(GlobalVariableKind kind, DateOnly today) => kind switch
    {
        GlobalVariableKind.InterestRate or GlobalVariableKind.InflationRate => new DateOnly(today.Year, today.Month, 1).AddMonths(1),
        GlobalVariableKind.SalaryIncrease => new DateOnly(today.Year + 1, 1, 1)
    };
#pragma warning restore CS8524

    /// <summary>The variable an address names, or null when it names none.</summary>
    public static GlobalVariableKind? Find(string? slug)
    {
        foreach (GlobalVariableKind kind in Kinds)
        {
            if (Slug(kind) == slug)
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>
    /// A value that is a single figure, such as <c>10.50%</c>, or null for one that is more than that.
    /// </summary>
    public static string? Figure(GlobalVariable value) => value switch
    {
        InterestRate rate => Percentage(rate.Percent),
        InflationRate rate => Percentage(rate.Percent),
        SalaryIncrease => null
    };

    /// <summary>
    /// A value on one line, such as <c>10.50%</c> or <c>Anna: January 5%, July 6%; Ben: March 4%</c>. Someone who isn't a
    /// member any more is left out.
    /// </summary>
    public static string Text(GlobalVariable value, IReadOnlyList<MemberDto> members) => value switch
    {
        InterestRate rate => Percentage(rate.Percent),
        InflationRate rate => Percentage(rate.Percent),
        SalaryIncrease salary => members.Where(member => salary.Increases.Any(increase => increase.Member.Value == member.Id)).ToList() is { Count: > 0 } named
            ? string.Join("; ", named.Select(member => $"{member.DisplayName}: {Increases(salary, member.Id)}"))
            : "None"
    };

    /// <summary>A value in a sentence, such as <c>10.50%</c> or <c>the salary increase</c>.</summary>
    public static string Named(GlobalVariable value) => Figure(value) ?? $"the {Name(value.Kind).ToLowerInvariant()}";

    /// <summary>One member's increases, such as <c>January 5%, July 6%</c>, or <c>None</c>.</summary>
    public static string Increases(SalaryIncrease salary, Guid member)
    {
        string increases = string.Join(
            ", ",
            salary.Increases
                .Where(increase => increase.Member == new UserId(member))
                .Select(increase => $"{Month(increase.Month)} {MoneyFormat.Editable(increase.Percent)}%"));
        return increases.Length == 0 ? "None" : increases;
    }

    /// <summary>A month's name.</summary>
    /// <param name="month">The month, from 1 to 12.</param>
    public static string Month(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);

    /// <summary>A date as the page shows it, such as <c>1 June 2027</c>.</summary>
    public static string Date(DateOnly date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads a percentage as a person types it: with a decimal point or a decimal comma, and with or without the sign.
    /// </summary>
    public static bool TryParsePercentage(string? text, out decimal percent) =>
        decimal.TryParse(
            text?.Trim().TrimEnd('%').Replace(',', '.'),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture,
            out percent);

    private static string Percentage(decimal percent) => $"{MoneyFormat.Number(percent)}%";
}
