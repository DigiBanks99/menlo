using Menlo.Lib.Budget.ValueObjects;
using System.Globalization;

namespace Menlo.Application.Budget;

/// <summary>
/// Writes amounts in the sentences that say what a change did to the plan.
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

    /// <summary>
    /// Says what the home loan's repayment becomes, from when, and the difference: "Your home loan repayment is planned at
    /// R 9 816 from June. That is R 168 a month less."
    /// </summary>
    /// <param name="repayment">The change.</param>
    /// <param name="currentYear">The current year. A month of another one is written with its year.</param>
    /// <returns>The sentence, or <see langword="null"/> when the repayment is the same in whole rand.</returns>
    public static string? Repayment(HomeLoanRepaymentChange repayment, int currentYear)
    {
        decimal after = InWholeRand(repayment.After.Amount);
        decimal difference = after - InWholeRand(repayment.Before.Amount);
        if (difference == 0m)
        {
            return null;
        }

        string month = repayment.Month.ToString(repayment.Month.Year == currentYear ? "MMMM" : "MMMM yyyy", CultureInfo.InvariantCulture);

        return $"Your home loan repayment is planned at {Rand(after)} from {month}. "
            + $"That is {Rand(Math.Abs(difference))} a month {(difference < 0m ? "less" : "more")}.";
    }
}
