using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// A payslip's tax worked out from the tax of a real payslip.
/// </summary>
public sealed class PayslipTaxTests
{
    [Test]
    [Arguments("48500", "15000")]
    [Arguments("50875", "15950")]
    [Arguments("50865.50", "15946.20")]
    [Arguments("47500", "14600")]
    [Arguments("0", "0")]
    public void TheTaxChangesByTheTopRateOfTheChangeAndNeverGoesBelowZero(string taxable, string expected) =>
        PayslipCalculator.Tax([Known(0, 15_000m, 48_500m, 40m)], 1, Rand(taxable)).ShouldBe(Rand(expected));

    [Test]
    [Arguments("100.01", "0.01")]
    [Arguments("100.05", "0.03")]
    public void HalfACentIsRoundedUp(string taxable, string expected) =>
        PayslipCalculator.Tax([Known(1, 0m, 100m, 50m)], 1, Rand(taxable)).ShouldBe(Rand(expected));

    [Test]
    [Arguments(1, "1000")]
    [Arguments(2, "1000")]
    [Arguments(3, "1000")]
    [Arguments(7, "1000")]
    [Arguments(8, "2000")]
    [Arguments(12, "2000")]
    public void AMonthUsesTheLatestKnownTaxAtOrBeforeItAndOneBeforeTheFirstUsesTheFirst(int month, string expected) =>
        PayslipCalculator.Tax([Known(8, 2_000m, 100m, 10m), Known(3, 1_000m, 100m, 10m)], month, Rand("100")).ShouldBe(Rand(expected));

    [Test]
    public void OneFromDecemberOfLastYearCountsUntilTheNext()
    {
        KnownTax[] known = [Known(KnownTax.DecemberBefore, 500m, 100m, 10m), Known(3, 1_000m, 100m, 10m)];

        PayslipCalculator.Tax(known, 1, Rand("100")).ShouldBe(Rand("500"));
        PayslipCalculator.Tax(known, 3, Rand("100")).ShouldBe(Rand("1000"));
    }

    private static KnownTax Known(int month, decimal tax, decimal taxable, decimal rate) =>
        new(month, Rand(tax), Rand(taxable), rate);

    private static Money Rand(string amount) => Rand(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture));

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
