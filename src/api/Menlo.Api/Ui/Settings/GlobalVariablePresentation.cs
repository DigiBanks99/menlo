using Menlo.Api.Budget;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// How the values of the global variables are written and read in Settings.
/// </summary>
internal static class GlobalVariablePresentation
{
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
    public static string Named(GlobalVariable value) => Figure(value) ?? $"the {GlobalVariableUi.Of(value).Name.ToLowerInvariant()}";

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
