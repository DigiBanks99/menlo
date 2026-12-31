using System.Globalization;

namespace Menlo.Application.Budget;

/// <summary>
/// Writes amounts in the sentences that say what a changed global variable did to the plan.
/// </summary>
internal static class PlanSentences
{
    // As the pages write an amount: the spaces don't break a line
    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = "\u00a0", NumberDecimalSeparator = "." };

    /// <summary>An amount of rand, with its cents when it has any: "R 9 816" or "R 932.28".</summary>
    /// <param name="amount">The amount, from zero.</param>
    public static string Rand(decimal amount) =>
        $"R\u00a0{amount.ToString(amount == decimal.Truncate(amount) ? "N0" : "N2", Numbers)}";

    /// <summary>An amount rounded to whole rand, as the pages round it.</summary>
    /// <param name="amount">The amount.</param>
    public static decimal InWholeRand(decimal amount) => decimal.Round(amount, 0, MidpointRounding.AwayFromZero);
}
