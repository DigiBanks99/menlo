using CSharpFunctionalExtensions;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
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
        GlobalVariableKind.InflationRate => "inflation-rate"
    };

    /// <summary>The variable's name.</summary>
    public static string Name(GlobalVariableKind kind) => kind switch
    {
        GlobalVariableKind.InterestRate => "Interest rate",
        GlobalVariableKind.InflationRate => "Inflation rate"
    };

    /// <summary>One line on what the variable is for.</summary>
    public static string Purpose(GlobalVariableKind kind) => kind switch
    {
        GlobalVariableKind.InterestRate => "What the bank charges on the home loan.",
        GlobalVariableKind.InflationRate => "How much prices went up by in a year."
    };

    /// <summary>Makes a value of the variable from a percentage, or says why it isn't allowed.</summary>
    public static Result<GlobalVariable, GlobalVariableError> Create(GlobalVariableKind kind, decimal percent) => kind switch
    {
        GlobalVariableKind.InterestRate => InterestRate.Create(percent).Map(rate => (GlobalVariable)rate),
        GlobalVariableKind.InflationRate => InflationRate.Create(percent).Map(rate => (GlobalVariable)rate)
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

    /// <summary>A value as the page shows it, such as <c>10.50%</c>.</summary>
    public static string Text(GlobalVariable value) => value switch
    {
        InterestRate rate => Percentage(rate.Percent),
        InflationRate rate => Percentage(rate.Percent)
    };

    /// <summary>A value as the form shows it for correcting, such as <c>10.5</c>.</summary>
    public static string Editable(GlobalVariable value) => value switch
    {
        InterestRate rate => MoneyFormat.Editable(rate.Percent),
        InflationRate rate => MoneyFormat.Editable(rate.Percent)
    };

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
