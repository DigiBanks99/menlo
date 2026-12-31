using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// The rate for an hour on a real payslip. It counts from its month until a later typed rate.
/// </summary>
public sealed class HourlyRate
{
    /// <summary>The month of a rate from December of the year before the budget's.</summary>
    public const int DecemberBefore = 0;

    /// <summary>
    /// Makes a rate from its month and amount.
    /// </summary>
    public HourlyRate(int month, Money amount)
    {
        Month = month;
        Amount = amount;
    }

    /// <summary>
    /// Gets the month it counts from: 1 to 12, or <see cref="DecemberBefore"/>.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets what an hour pays, above R0.
    /// </summary>
    public Money Amount { get; internal set; }

    /// <summary>
    /// Whether a month can have a typed rate: a month of the year, or December of the year before.
    /// </summary>
    public static bool IsValidMonth(int month) => month is >= DecemberBefore and <= PlanCalculator.MonthsInYear;
}
