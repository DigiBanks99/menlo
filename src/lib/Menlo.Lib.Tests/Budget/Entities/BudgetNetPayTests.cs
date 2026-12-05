using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// A payslip's net pay, planned from its lines on every commit that touches them, and its taxable income, with the
/// current month pinned.
/// </summary>
public sealed class BudgetNetPayTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void ThePayslipExampleHasATaxableIncomeOfR49000AndANetPayOfR35500()
    {
        Fixture f = NewFixture();

        f.Budget.Commit(5, f.Amounts(45_000, 6_000, 2_000, 6_500, 1_000), May2027);

        ItShouldPlanTheNetPayInEveryOpenMonth();
        ItShouldReadTheTaxableIncome();

        void ItShouldPlanTheNetPayInEveryOpenMonth() => f.NetPay.PlannedAmounts
            .Where(p => p.Month >= 5).Select(p => p.Amount.Amount)
            .ShouldAllBe(a => a == 35_500m);

        void ItShouldReadTheTaxableIncome() => f.Budget.TaxableIncome(f.Payslip.Id).Value
            .Skip(4).Select(m => m.Amount).ShouldAllBe(a => a == 49_000m);
    }

    [Test]
    public void ANetPayFollowsACommitFromTheMonthItStartsInAndLeavesEarlierMonthsAlone()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, f.Amounts(45_000, 6_000, 2_000, 6_500, 1_000), May2027);

        f.Budget.Commit(8, [new LineAmount(f.Earning.Id, Rand(50_000))], May2027);

        f.NetPay.PlannedAmounts.Where(p => p.Month is >= 5 and <= 7).Select(p => p.Amount.Amount)
            .ShouldAllBe(a => a == 35_500m);
        f.NetPay.PlannedAmounts.Where(p => p.Month >= 8).Select(p => p.Amount.Amount)
            .ShouldAllBe(a => a == 40_500m);
    }

    [Test]
    public void AFrozenMonthKeepsItsNetPay()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, f.Amounts(45_000, 6_000, 2_000, 6_500, 1_000), new DateOnly(2027, 1, 1));

        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(50_000))], May2027);

        f.NetPay.PlannedAmounts.Single(p => p.Month == 4).Amount.Amount.ShouldBe(35_500m);
        f.NetPay.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(40_500m);
    }

    [Test]
    public void ACompanyContributionRaisesTaxableIncomeButNotNetPay()
    {
        Fixture f = NewFixture();

        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(10_000)), new LineAmount(f.Contribution.Id, Rand(1_500))], May2027);

        f.NetPay.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(10_000m);
        f.Budget.TaxableIncome(f.Payslip.Id).Value[4].Amount.ShouldBe(11_500m);
    }

    [Test]
    public void AnOverrideOnTheNetPayStaysOnTopOfWhatItsLinesWorkOut()
    {
        Fixture f = NewFixture();
        f.Budget.Override(f.NetPay.Id, 6, Rand(30_000), May2027);

        f.Budget.Commit(5, f.Amounts(45_000, 6_000, 2_000, 6_500, 1_000), May2027);

        PlannedAmount june = f.NetPay.PlannedAmounts.Single(p => p.Month == 6);
        june.Amount.Amount.ShouldBe(30_000m);
        june.CalculatedAmount.Amount.ShouldBe(35_500m);
    }

    [Test]
    public void AnotherPayslipsLinesDoNotTouchThisNetPay()
    {
        Fixture f = NewFixture();
        Payslip other = f.Budget.AddPayslip("Side job", Wilma, new HashSet<UserId> { Wilma }).Value;
        Line otherEarning = AddPayslipLine(f.Budget, other, PayslipKind.Earning);

        f.Budget.Commit(5, [new LineAmount(otherEarning.Id, Rand(1_000))], May2027);

        f.NetPay.PlannedAmounts.ShouldBeEmpty();
        f.Budget.Lines.Single(l => l.Id == other.NetPayLineId).PlannedAmounts
            .Single(p => p.Month == 5).Amount.Amount.ShouldBe(1_000m);
    }

    [Test]
    public void AMonthWithNothingPlannedHasNoTaxableIncome()
    {
        Fixture f = NewFixture();

        f.Budget.TaxableIncome(f.Payslip.Id).Value.ShouldAllBe(m => m.Amount == 0m);
    }

    [Test]
    public void ThePayslipMustBeInTheBudgetToReadItsTaxableIncome()
    {
        Fixture f = NewFixture();

        f.Budget.TaxableIncome(PayslipId.NewId()).IsFailure.ShouldBeTrue();
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Main job", Wilma, new HashSet<UserId> { Wilma }).Value;
        return new Fixture(
            budget,
            payslip,
            AddPayslipLine(budget, payslip, PayslipKind.Earning),
            AddPayslipLine(budget, payslip, PayslipKind.CompanyContribution),
            AddPayslipLine(budget, payslip, PayslipKind.DeductionBeforeTax),
            AddPayslipLine(budget, payslip, PayslipKind.Tax),
            AddPayslipLine(budget, payslip, PayslipKind.DeductionAfterTax));
    }

    private static Line AddPayslipLine(BudgetAggregate budget, Payslip payslip, PayslipKind kind) => budget.AddLine(
        new NewLine(
            budget.Lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId,
            $"{kind} of {payslip.Name}",
            kind is PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense,
            LineType.Fixed,
            [],
            Beneficiary.ForMember(Wilma),
            PayslipId: payslip.Id,
            PayslipKind: kind),
        new HashSet<UserId> { Wilma },
        new HashSet<BeneficiaryTagId>()).Value;

    private sealed record Fixture(
        BudgetAggregate Budget,
        Payslip Payslip,
        Line Earning,
        Line Contribution,
        Line BeforeTax,
        Line Tax,
        Line AfterTax)
    {
        public Line NetPay => Budget.Lines.Single(l => l.Id == Payslip.NetPayLineId);

        public IReadOnlyList<LineAmount> Amounts(decimal earning, decimal contribution, decimal beforeTax, decimal tax, decimal afterTax) =>
        [
            new(Earning.Id, Rand(earning)),
            new(Contribution.Id, Rand(contribution)),
            new(BeforeTax.Id, Rand(beforeTax)),
            new(Tax.Id, Rand(tax)),
            new(AfterTax.Id, Rand(afterTax))
        ];
    }
}
