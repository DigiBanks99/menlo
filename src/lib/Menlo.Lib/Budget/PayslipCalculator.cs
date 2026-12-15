using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// Works out a payslip's figures for a month from what its lines plan. Both are pure functions of the lines' amounts.
/// </summary>
public static class PayslipCalculator
{
    /// <summary>
    /// A payslip's net pay for a month: what the employer pays into the bank. Earnings, less deductions before tax, tax
    /// and deductions after tax. Company contributions are paid on the member's behalf, so they aren't in it.
    /// </summary>
    /// <param name="lines">The payslip's lines for the month, each with its kind and what it plans.</param>
    public static Money NetPay(IEnumerable<(PayslipKind Kind, Money Amount)> lines)
    {
        decimal net = 0m;
        foreach ((PayslipKind kind, Money amount) in lines)
        {
            net += kind switch
            {
                PayslipKind.Earning => amount.Amount,
                PayslipKind.DeductionBeforeTax or PayslipKind.Tax or PayslipKind.DeductionAfterTax => -amount.Amount,
                _ => 0m
            };
        }

        return Money.Create(net, PlanCalculator.Currency).Value;
    }

    /// <summary>
    /// A payslip's taxable income for a month: earnings plus company contributions, less deductions before tax. A plain
    /// sum to help plan the tax line, not a tax calculation.
    /// </summary>
    /// <param name="lines">The payslip's lines for the month, each with its kind and what it plans.</param>
    public static Money TaxableIncome(IEnumerable<(PayslipKind Kind, Money Amount)> lines)
    {
        decimal taxable = 0m;
        foreach ((PayslipKind kind, Money amount) in lines)
        {
            taxable += kind switch
            {
                PayslipKind.Earning or PayslipKind.CompanyContribution => amount.Amount,
                PayslipKind.DeductionBeforeTax => -amount.Amount,
                _ => 0m
            };
        }

        return Money.Create(taxable, PlanCalculator.Currency).Value;
    }

    /// <summary>
    /// A payslip's gross pay for a month: what its earnings lines plan. Company contributions and deductions aren't
    /// part of it.
    /// </summary>
    /// <param name="lines">The payslip's lines for the month, each with its kind and what it plans.</param>
    public static Money Gross(IEnumerable<(PayslipKind Kind, Money Amount)> lines) =>
        Money.Create(lines.Where(l => l.Kind == PayslipKind.Earning).Sum(l => l.Amount.Amount), PlanCalculator.Currency).Value;

    /// <summary>
    /// A percentage line's amount for a month: its rate, a percentage, of what its base plans, rounded to the cent.
    /// </summary>
    /// <param name="rate">The percentage, from 0 to 100.</param>
    /// <param name="amount">What the base plans for the month.</param>
    public static Money PercentOf(decimal rate, Money amount) =>
        Money.Create(decimal.Round(rate * amount.Amount / 100m, 2, MidpointRounding.AwayFromZero), PlanCalculator.Currency).Value;
}
