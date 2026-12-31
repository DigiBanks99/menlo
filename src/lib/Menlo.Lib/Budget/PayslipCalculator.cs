using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// Works out a payslip's figures for a month from what its lines plan. They are pure functions of the lines' amounts.
/// </summary>
public static class PayslipCalculator
{
    /// <summary>
    /// A payslip's net pay for a month: what the employer pays into the bank. Earnings, less deductions before tax, tax
    /// and deductions after tax. Company contributions are paid on the member's behalf, so they aren't in it.
    /// </summary>
    /// <param name="lines">The payslip's lines for the month, each with its kind and what it plans.</param>
    public static Money NetPay(IEnumerable<PayslipAmount> lines)
    {
        decimal net = 0m;
        foreach ((PayslipKind kind, Money amount, _) in lines)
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
    /// A payslip's taxable income for a month: earnings plus the company contributions that are taxed, less deductions
    /// before tax.
    /// </summary>
    /// <param name="lines">The payslip's lines for the month, each with its kind and what it plans.</param>
    public static Money TaxableIncome(IEnumerable<PayslipAmount> lines)
    {
        decimal taxable = 0m;
        foreach ((PayslipKind kind, Money amount, bool isTaxed) in lines)
        {
            taxable += kind switch
            {
                PayslipKind.Earning => amount.Amount,
                PayslipKind.CompanyContribution when isTaxed => amount.Amount,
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
    public static Money Gross(IEnumerable<PayslipAmount> lines) =>
        Money.Create(lines.Where(l => l.Kind == PayslipKind.Earning).Sum(l => l.Amount.Amount), PlanCalculator.Currency).Value;

    /// <summary>
    /// A payslip's tax for a month, from the tax of a real payslip: the known tax, plus the top rate of what the month's
    /// taxable income differs from the known one by. It is rounded to the cent and never below R0. The known tax is the
    /// latest one at or before the month, or the first one for a month before it.
    /// </summary>
    /// <param name="knownTaxes">The payslip's known taxes, at least one, in any order.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="taxableIncome">The payslip's taxable income for the month.</param>
    public static Money Tax(IReadOnlyCollection<KnownTax> knownTaxes, int month, Money taxableIncome)
    {
        KnownTax known = knownTaxes.Where(k => k.Month <= month).MaxBy(k => k.Month) ?? knownTaxes.MinBy(k => k.Month)!;
        decimal change = known.TopRate * (taxableIncome.Amount - known.TaxableIncome.Amount) / 100m;
        decimal tax = decimal.Round(known.Tax.Amount + change, 2, MidpointRounding.AwayFromZero);

        return Money.Create(Math.Max(tax, 0m), PlanCalculator.Currency).Value;
    }

    /// <summary>
    /// What a fund takes from a month's package: its percentage of it, rounded to the cent, or its fixed amount.
    /// </summary>
    /// <param name="package">The month's package.</param>
    /// <param name="share">What the fund takes.</param>
    public static Money Fund(Money package, FundShare share) => share switch
    {
        PercentOfPackage percent => PercentOf(percent.Percent, package),
        FixedFundAmount amount => amount.Amount
    };

    /// <summary>
    /// The cash of a month: the package less the funds, and never below R0.
    /// </summary>
    /// <param name="package">The month's package.</param>
    /// <param name="funds">What each fund plans in the month.</param>
    public static Money Cash(Money package, IEnumerable<Money> funds) =>
        Money.Create(Math.Max(package.Amount - funds.Sum(fund => fund.Amount), 0m), PlanCalculator.Currency).Value;

    /// <summary>
    /// The pay of a month for hours: the hours times the rate, rounded to the cent.
    /// </summary>
    /// <param name="rate">What an hour pays.</param>
    /// <param name="hours">The hours that are paid in the month.</param>
    public static Money HourlyPay(Money rate, decimal hours) =>
        Money.Create(decimal.Round(rate.Amount * hours, 2, MidpointRounding.AwayFromZero), PlanCalculator.Currency).Value;

    /// <summary>
    /// A percentage line's amount for a month: its rate, a percentage, of what its base plans, rounded to the cent.
    /// </summary>
    /// <param name="rate">The percentage, from 0 to 100.</param>
    /// <param name="amount">What the base plans for the month.</param>
    public static Money PercentOf(decimal rate, Money amount) =>
        Money.Create(decimal.Round(rate * amount.Amount / 100m, 2, MidpointRounding.AwayFromZero), PlanCalculator.Currency).Value;
}

/// <summary>
/// What one of a payslip's lines plans for a month.
/// </summary>
/// <param name="Kind">What the line is on its payslip.</param>
/// <param name="Amount">What it plans.</param>
/// <param name="IsTaxed">Whether a company contribution is taxed. It says nothing about the other kinds.</param>
public readonly record struct PayslipAmount(PayslipKind Kind, Money Amount, bool IsTaxed = true);
