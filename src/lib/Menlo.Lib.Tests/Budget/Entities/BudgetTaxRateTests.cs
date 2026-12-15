using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// A payslip's tax line planned as a rate of the payslip's gross, with the current month pinned to May.
/// </summary>
public sealed class BudgetTaxRateTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void ARatedTaxLinePlansTheRateTimesTheGrossEachMonthRoundedToTheCent()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(45_000.55m)), new LineAmount(f.Contribution.Id, Rand(6_000))], May2027);

        Result<Line, BudgetError> set = Set(f, 18.3333m);

        set.IsSuccess.ShouldBeTrue();
        f.Tax.PlannedAmounts.Where(p => p.Month >= 5).Select(p => p.Amount.Amount)
            .ShouldAllBe(a => a == 8_250.09m);
        f.Tax.TaxRate.ShouldBe(18.3333m);
    }

    [Test]
    public void ACommitToAnEarningsLineFromJulyChangesTaxAndNetPayFromJuly()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000))], May2027);
        Set(f, 25m);

        f.Budget.Commit(7, [new LineAmount(f.Earning.Id, Rand(50_000))], May2027);

        f.Tax.PlannedAmounts.Where(p => p.Month is >= 5 and <= 6).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 10_000m);
        f.Tax.PlannedAmounts.Where(p => p.Month >= 7).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 12_500m);
        f.NetPay.PlannedAmounts.Where(p => p.Month is >= 5 and <= 6).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 30_000m);
        f.NetPay.PlannedAmounts.Where(p => p.Month >= 7).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 37_500m);
    }

    [Test]
    public void AnOverrideOnARatedLineWinsInItsMonthAndKeepsTheCalculatedAmountBeneath()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000))], May2027);
        Set(f, 25m);

        f.Budget.Override(f.Tax.Id, 6, Rand(9_000), May2027);
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(44_000))], May2027);

        PlannedAmount june = f.Tax.PlannedAmounts.Single(p => p.Month == 6);
        june.Amount.Amount.ShouldBe(9_000m);
        june.CalculatedAmount.Amount.ShouldBe(11_000m);
        f.NetPay.PlannedAmounts.Single(p => p.Month == 6).Amount.Amount.ShouldBe(35_000m);
    }

    [Test]
    public void ARatedLineRefusesCommitsAndEveryOtherChangeToItsAmount()
    {
        Fixture f = NewFixture();
        Trigger trigger = f.Budget.AddTrigger("New job", 8, May2027).Value;
        Set(f, 25m);

        f.Budget.Commit(5, [new LineAmount(f.Tax.Id, Rand(1))], May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Budget.AddYearlyChange(f.Tax.Id, 6, 10m, null, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Budget.AddSeasonalVariation(f.Tax.Id, [6], 10m, null, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Budget.AddConditionalChange(f.Tax.Id, trigger.Id, 10m, null, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Tax.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 0m);
    }

    [Test]
    public void ClearingTheRateReturnsTheLineToItsDatedChanges()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000)), new LineAmount(f.Tax.Id, Rand(7_000))], May2027);
        Set(f, 25m);
        f.Tax.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(10_000m);

        Result<Line, BudgetError> cleared = f.Budget.SetTaxRate(f.Tax.Id, null, May2027);

        cleared.IsSuccess.ShouldBeTrue();
        f.Tax.TaxRate.ShouldBeNull();
        f.Tax.PlannedAmounts.Where(p => p.Month >= 5).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 7_000m);
        f.NetPay.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(33_000m);
        f.Budget.Commit(6, [new LineAmount(f.Tax.Id, Rand(8_000))], May2027).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ChangingTheRateRecalculatesFromTheCurrentMonthAndFrozenMonthsKeepTheirAmounts()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Earning.Id, Rand(40_000))], new DateOnly(2027, 1, 1));
        f.Budget.SetTaxRate(f.Tax.Id, 20m, new DateOnly(2027, 1, 1));

        Set(f, 30m);

        f.Tax.PlannedAmounts.Where(p => p.Month is >= 1 and <= 4).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 8_000m);
        f.Tax.PlannedAmounts.Where(p => p.Month >= 5).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 12_000m);
        f.NetPay.PlannedAmounts.Single(p => p.Month == 4).Amount.Amount.ShouldBe(32_000m);
        f.NetPay.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(28_000m);
    }

    [Test]
    public void OnlyEarningsMakeUpTheGross()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(10_000)), new LineAmount(f.Contribution.Id, Rand(5_000)), new LineAmount(f.BeforeTax.Id, Rand(2_000))], May2027);

        Set(f, 10m);

        f.Tax.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(1_000m);
    }

    [Test]
    public void YearCopyCarriesTheRateAndPlansItFromNextYearsGross()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000))], May2027);
        Set(f, 25m);

        BudgetAggregate next = f.Budget.CopyToNextYear().Value;

        Line copy = next.Lines.Single(l => l.CopiedFromLineId == f.Tax.Id);
        copy.TaxRate.ShouldBe(25m);
        copy.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 10_000m);
    }

    [Test]
    public void ARateOutsideZeroToOneHundredOrWithTooManyDecimalsIsRefused()
    {
        Fixture f = NewFixture();

        foreach (decimal rate in new[] { -0.0001m, 100.0001m, 12.34567m })
        {
            f.Budget.SetTaxRate(f.Tax.Id, rate, May2027).Error.ShouldBeOfType<InvalidTaxRateError>();
        }

        f.Budget.SetTaxRate(f.Tax.Id, 0m, May2027).IsSuccess.ShouldBeTrue();
        f.Budget.SetTaxRate(f.Tax.Id, 100m, May2027).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void OnlyAPayslipsTaxLineTakesARate()
    {
        Fixture f = NewFixture();

        f.Budget.SetTaxRate(f.Earning.Id, 10m, May2027).Error.ShouldBeOfType<TaxRateNotTaxLineError>();
        f.Budget.SetTaxRate(f.NetPay.Id, 10m, May2027).Error.ShouldBeOfType<TaxRateNotTaxLineError>();
        f.Budget.SetTaxRate(LineId.NewId(), 10m, May2027).Error.ShouldBeOfType<LineNotFoundError>();
        f.Budget.SetTaxRate(f.Earning.Id, null, May2027).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ARatedLineCantBecomeAnotherKindOfPayslipLine()
    {
        Fixture f = NewFixture();
        Set(f, 10m);

        Result<Line, BudgetError> edited = f.Budget.EditLine(
            f.Tax.Id,
            new LineChanges(null, null, null, null, null, null, f.Payslip.Id, PayslipKind.DeductionAfterTax),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>());

        edited.Error.ShouldBeOfType<TaxRateNotTaxLineError>();
    }

    [Test]
    public void ARatedLineRefusesAProposalsChangeWhenItIsStaged()
    {
        Fixture f = NewFixture();
        Set(f, 10m);
        Proposal proposal = f.Budget.CreateProposal("Cut tax").Value;
        Trigger trigger = f.Budget.AddTrigger("New school", 8, May2027).Value;

        Result<ProposalChange, BudgetError> dated = f.Budget.StageDatedChange(proposal.Id, f.Tax.Id, 6, Rand(100));
        Result<ProposalChange, BudgetError> conditional = f.Budget.StageConditionalChange(proposal.Id, f.Tax.Id, trigger.Id, 10m, null);

        dated.Error.ShouldBeOfType<LineIsCalculatedError>();
        conditional.Error.ShouldBeOfType<LineIsCalculatedError>();
        proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void AnotherLineOfTheSamePayslipStillTakesAProposalsChanges()
    {
        Fixture f = NewFixture();
        Set(f, 10m);
        Proposal proposal = f.Budget.CreateProposal("Raise").Value;
        Trigger trigger = f.Budget.AddTrigger("New school", 8, May2027).Value;

        f.Budget.StageDatedChange(proposal.Id, f.Earning.Id, 6, Rand(100)).IsSuccess.ShouldBeTrue();
        f.Budget.StageConditionalChange(proposal.Id, f.Earning.Id, trigger.Id, 10m, null).IsSuccess.ShouldBeTrue();
    }

    private static Result<Line, BudgetError> Set(Fixture f, decimal rate) => f.Budget.SetTaxRate(f.Tax.Id, rate, May2027);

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
            AddPayslipLine(budget, payslip, PayslipKind.Tax));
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

    private sealed record Fixture(BudgetAggregate Budget, Payslip Payslip, Line Earning, Line Contribution, Line BeforeTax, Line Tax)
    {
        public Line NetPay => Budget.Lines.Single(l => l.Id == Payslip.NetPayLineId);
    }
}
