using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// The tax of a real payslip: what was taxed, what tax came off it and the member's top rate. From its month on, a
/// payslip's planned tax is this tax, plus or minus the top rate of what the month's taxable income differs by. It keeps
/// the taxable income it was typed with, whatever the plan does afterwards.
/// </summary>
public sealed class KnownTax
{
    /// <summary>The month of a payslip from December of the year before the budget's.</summary>
    public const int DecemberBefore = 0;

    /// <summary>
    /// Makes a known tax from its month, tax, taxable income and top rate, as they were typed.
    /// </summary>
    public KnownTax(int month, Money tax, Money taxableIncome, decimal topRate)
    {
        Month = month;
        Tax = tax;
        TaxableIncome = taxableIncome;
        TopRate = topRate;
    }

    /// <summary>
    /// Gets the month the payslip is from: 1 to 12, or <see cref="DecemberBefore"/>.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the tax on the payslip.
    /// </summary>
    public Money Tax { get; internal set; }

    /// <summary>
    /// Gets the taxable income on the payslip.
    /// </summary>
    public Money TaxableIncome { get; internal set; }

    /// <summary>
    /// Gets the top rate: the part of an extra R100 that goes to tax, from 0 to 100 with up to four decimals.
    /// </summary>
    public decimal TopRate { get; internal set; }

    /// <summary>
    /// Whether a month can have a known tax: a month of the year, or December of the year before.
    /// </summary>
    public static bool IsValidMonth(int month) => month is >= DecemberBefore and <= PlanCalculator.MonthsInYear;
}
