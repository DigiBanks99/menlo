using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// A payslip whose tax is worked out from the last known tax. From January it earns R45 000 in cash and R4 500 in
/// allowance, the company adds R2 000 and R1 000 comes off before tax, so R50 500 is taxable.
/// </summary>
public sealed class BudgetKnownTaxTests
{
    private const decimal Taxable = 50_500m;

    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly May = new(2027, 5, 1);

    [Test]
    public void TheTaxIsPlannedFromTheKnownTaxAndNetPayAfterIt()
    {
        Fixture f = NewFixture();

        Know(f, 0, 15_000m, 48_500m, 40m).IsSuccess.ShouldBeTrue();

        f.Payslip.KnownTaxLineId.ShouldBe(f.Tax.Id);
        Planned(f.Tax).ShouldAllBe(tax => tax == 15_800m);
        Planned(f.NetPay).ShouldAllBe(net => net == 49_500m - 1_000m - 15_800m);
        f.Budget.DomainEvents.OfType<PayslipKnownTaxSetEvent>().ShouldHaveSingleItem().LineId.ShouldBe(f.Tax.Id);
    }

    [Test]
    [Arguments(5_500, 16_200)]
    [Arguments(3_500, 15_400)]
    public void AHigherOrLowerAllowanceMovesTheTaxByTheTopRate(int allowance, int tax)
    {
        Fixture f = NewFixture();
        Know(f, 0, 15_000m, 48_500m, 40m);

        f.Budget.Commit(6, [new LineAmount(f.Allowance.Id, Rand(allowance))], January);

        Planned(f.Tax)[..5].ShouldAllBe(planned => planned == 15_800m);
        Planned(f.Tax)[5..].ShouldAllBe(planned => planned == tax);
        Planned(f.NetPay)[11].ShouldBe(45_000m + allowance - 1_000m - tax);
    }

    [Test]
    public void AContributionThatIsNotTaxedDoesNotChangeTheTax()
    {
        Fixture f = NewFixture();
        Know(f, 0, 15_000m, 48_500m, 40m);

        SetTaxed(f, false).IsSuccess.ShouldBeTrue();

        Planned(f.Tax).ShouldAllBe(tax => tax == 15_000m);
        Planned(f.NetPay).ShouldAllBe(net => net == 33_500m);
        f.Budget.TaxableIncome(f.Payslip.Id).Value.ShouldAllBe(taxable => taxable.Amount == 48_500m);

        f.Budget.Commit(1, [new LineAmount(f.Contribution.Id, Rand(9_000))], January);
        Planned(f.Tax).ShouldAllBe(tax => tax == 15_000m);

        SetTaxed(f, true);
        Planned(f.Tax).ShouldAllBe(tax => tax == 18_600m);
    }

    [Test]
    public void WithoutAKnownTaxLeavingAContributionOutOnlyChangesTheTaxableIncome()
    {
        Fixture f = NewFixture();
        f.Budget.SetPercentage(f.Tax.Id, PercentOfGross(f, 30m), January);
        List<decimal> net = Planned(f.NetPay);

        SetTaxed(f, false);

        Planned(f.Tax).ShouldAllBe(tax => tax == 14_850m);
        Planned(f.NetPay).ShouldBe(net);
        f.Budget.TaxableIncome(f.Payslip.Id).Value[0].Amount.ShouldBe(48_500m);
    }

    [Test]
    public void ANewKnownTaxCountsFromItsMonthAndEarlierMonthsDoNotChange()
    {
        Fixture f = NewFixture();
        Know(f, 0, 15_000m, Taxable, 40m);

        Know(f, 3, 16_000m, Taxable, 45m);

        Planned(f.Tax)[..2].ShouldAllBe(tax => tax == 15_000m);
        Planned(f.Tax)[2..].ShouldAllBe(tax => tax == 16_000m);
    }

    [Test]
    public void ASecondKnownTaxForAMonthReplacesTheFirst()
    {
        Fixture f = NewFixture();
        Know(f, 3, 15_000m, Taxable, 40m);

        Know(f, 3, 16_000m, Taxable, 45m);

        KnownTax known = f.Payslip.KnownTaxes.ShouldHaveSingleItem();
        (known.Tax.Amount, known.TaxableIncome.Amount, known.TopRate).ShouldBe((16_000m, Taxable, 45m));
        Planned(f.Tax).ShouldAllBe(tax => tax == 16_000m);
    }

    [Test]
    public void FrozenMonthsAreNeverWritten()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Tax.Id, Rand(9_000))], January);

        Know(f, 0, 15_000m, Taxable, 40m, May);

        Planned(f.Tax)[..4].ShouldAllBe(tax => tax == 9_000m);
        Planned(f.Tax)[4..].ShouldAllBe(tax => tax == 15_000m);
    }

    [Test]
    public void AMonthTypedOverWinsAndKeepsTheWorkedOutTaxBeneathIt()
    {
        Fixture f = NewFixture();
        f.Budget.Override(f.Tax.Id, 6, Rand(12_345), January);

        Know(f, 0, 15_000m, Taxable, 40m);

        f.Tax.PlannedAmounts.Single(p => p.Month == 6).ShouldSatisfyAllConditions(
            june => june.Amount.Amount.ShouldBe(12_345m),
            june => june.CalculatedAmount.Amount.ShouldBe(15_000m));
        Planned(f.NetPay)[5].ShouldBe(49_500m - 1_000m - 12_345m);
        f.Budget.Override(f.Tax.Id, 7, Rand(1), January).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void TheFirstKnownTaxTakesThePercentageAndTypedChangesFromTheCurrentMonth()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Tax.Id, Rand(9_000))], January);
        f.Budget.Commit(8, [new LineAmount(f.Tax.Id, Rand(9_500))], January);
        f.Budget.AddYearlyChange(f.Tax.Id, 6, 10m, null, January);

        Know(f, 0, 15_000m, Taxable, 40m, May);

        f.Tax.Changes.ShouldHaveSingleItem().Month.ShouldBe(1);
        f.Tax.YearlyChanges.ShouldBeEmpty();

        Fixture g = NewFixture();
        g.Budget.SetPercentage(g.Tax.Id, PercentOfGross(g, 30m), January);
        Know(g, 0, 15_000m, Taxable, 40m);
        g.Tax.Percentage.ShouldBeNull();
        Planned(g.Tax).ShouldAllBe(tax => tax == 15_000m);
    }

    [Test]
    public void TypedAmountsAndAPercentageAreRefused()
    {
        Fixture f = NewFixture();
        Trigger trigger = f.Budget.AddTrigger("Move", 6, January).Value;
        Proposal proposal = f.Budget.CreateProposal("Raise").Value;
        Know(f, 0, 15_000m, Taxable, 40m);

        BudgetError[] refused =
        [
            f.Budget.Commit(1, [new LineAmount(f.Tax.Id, Rand(1))], January).Error,
            f.Budget.SetPercentage(f.Tax.Id, PercentOfGross(f, 30m), January).Error,
            f.Budget.AddYearlyChange(f.Tax.Id, 6, 10m, null, January).Error,
            f.Budget.AddConditionalChange(f.Tax.Id, trigger.Id, 10m, null, January).Error,
            f.Budget.AddSeasonalVariation(f.Tax.Id, [6], 10m, null, January).Error,
            f.Budget.StageDatedChange(proposal.Id, f.Tax.Id, 6, Rand(1)).Error,
            f.Budget.StagePercentage(proposal.Id, f.Tax.Id, PercentOfGross(f, 30m)).Error,
            Edit(f, f.Tax, new LineChanges(PayslipId: f.Payslip.Id, PayslipKind: PayslipKind.DeductionAfterTax)).Error,
            Edit(f, f.Tax, new LineChanges(LineType: LineType.Event)).Error
        ];

        refused.ShouldAllBe(error => error is LineFollowsKnownTaxError);
        f.Budget.CanFollow(f.Tax.Id, PercentageBase.OfPayslip(f.Payslip.Id)).ShouldBeFalse();
        Planned(f.Tax).ShouldAllBe(tax => tax == 15_000m);
        Edit(f, f.Tax, new LineChanges(Name: "PAYE", PayslipId: f.Payslip.Id, PayslipKind: PayslipKind.Tax)).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void AProposalStagedBeforeTheKnownTaxCannotTypeOverItAtCommit()
    {
        Fixture f = NewFixture();
        Proposal typed = f.Budget.CreateProposal("Typed").Value;
        Proposal percentage = f.Budget.CreateProposal("Percentage").Value;
        f.Budget.StageDatedChange(typed.Id, f.Tax.Id, 6, Rand(1)).IsSuccess.ShouldBeTrue();
        f.Budget.StagePercentage(percentage.Id, f.Tax.Id, PercentOfGross(f, 10m)).IsSuccess.ShouldBeTrue();
        Know(f, 0, 15_000m, Taxable, 40m);

        PreviewedLine shown = f.Budget.Preview([percentage.Id], January).Value.Lines.Single(l => l.Id == f.Tax.Id);

        shown.Months.ShouldAllBe(month => month.Amount.Amount == 15_000m);
        shown.Percentage.ShouldBeNull();
        f.Budget.CommitProposal(typed.Id, January).Error.ShouldBeOfType<LineFollowsKnownTaxError>();
        f.Budget.CommitProposal(percentage.Id, January).Error.ShouldBeOfType<LineFollowsKnownTaxError>();
    }

    [Test]
    public void AProposalsPreviewPlansTheTaxAfterWhatItFollowsAndNetPayAfterIt()
    {
        Fixture f = NewFixture();
        Know(f, 0, 15_000m, Taxable, 40m);
        Proposal proposal = f.Budget.CreateProposal("Raise").Value;
        f.Budget.StageDatedChange(proposal.Id, f.Allowance.Id, 6, Rand(5_500));

        PlanPreview preview = f.Budget.Preview([proposal.Id], January).Value;

        PreviewedLine tax = preview.Lines.Single(l => l.Id == f.Tax.Id);
        PreviewedLine net = preview.Lines.Single(l => l.Id == f.NetPay.Id);
        tax.Months[4].Amount.Amount.ShouldBe(15_000m);
        tax.Months[5].Amount.Amount.ShouldBe(15_400m);
        tax.Months[5].Layers.ShouldBe([PlanLayer.WorkedOut]);
        net.Months[5].Amount.Amount.ShouldBe(50_500m - 1_000m - 15_400m);
        Planned(f.Tax).ShouldAllBe(planned => planned == 15_000m);

        f.Budget.CommitProposal(proposal.Id, January).IsSuccess.ShouldBeTrue();
        Planned(f.Tax)[5].ShouldBe(15_400m);
        Planned(f.NetPay)[5].ShouldBe(net.Months[5].Amount.Amount);
    }

    [Test]
    public void ItIsPlannedAfterPercentageLinesOnThePayslip()
    {
        Fixture f = NewFixture();
        f.Budget.SetPercentage(f.BeforeTax.Id, PercentOfGross(f, 10m), January);
        Know(f, 0, 15_000m, 49_500m + 2_000m - 4_950m, 40m);
        Planned(f.Tax).ShouldAllBe(tax => tax == 15_000m);

        f.Budget.Commit(1, [new LineAmount(f.Cash.Id, Rand(46_000))], January);

        Planned(f.BeforeTax)[0].ShouldBe(5_050m);
        Planned(f.Tax)[0].ShouldBe(15_360m);
        Planned(f.NetPay)[0].ShouldBe(50_500m - 5_050m - 15_360m);
    }

    [Test]
    public void ALineTheTaxFollowsCannotFollowTheTaxOrTheNetPay()
    {
        Fixture f = NewFixture();
        f.Budget.SetPercentage(f.Allowance.Id, Percentage.Create(10m, PercentageBase.OfLine(f.Tax.Id)).Value, January).IsSuccess.ShouldBeTrue();

        Know(f, 0, 15_000m, Taxable, 40m).Error.ShouldBeOfType<PercentageCycleError>();
        f.Payslip.KnownTaxes.ShouldBeEmpty();

        f.Budget.SetPercentage(f.Allowance.Id, null, January);
        Know(f, 0, 15_000m, Taxable, 40m).IsSuccess.ShouldBeTrue();
        f.Budget.SetPercentage(f.Allowance.Id, Percentage.Create(10m, PercentageBase.OfLine(f.Tax.Id)).Value, January)
            .Error.ShouldBeOfType<PercentageCycleError>();
        f.Budget.SetPercentage(f.Cash.Id, Percentage.Create(10m, PercentageBase.OfLine(f.NetPay.Id)).Value, January)
            .Error.ShouldBeOfType<PercentageCycleError>();
    }

    [Test]
    public void AContributionThatFollowsTheTaxCannotBeTaxed()
    {
        Fixture f = NewFixture();
        SetTaxed(f, false);
        Know(f, 0, 15_000m, 48_500m, 40m);
        f.Budget.SetPercentage(f.Contribution.Id, Percentage.Create(10m, PercentageBase.OfLine(f.Tax.Id)).Value, January).IsSuccess.ShouldBeTrue();

        SetTaxed(f, true).Error.ShouldBeOfType<PercentageCycleError>();

        f.Contribution.IsTaxed.ShouldBeFalse();
    }

    [Test]
    public void AKnownTaxThatCannotBeRightIsRefusedAndNothingChanges()
    {
        Fixture f = NewFixture();

        Know(f, 13, 1m, 1m, 40m).Error.ShouldBeOfType<InvalidKnownTaxError>();
        Know(f, -1, 1m, 1m, 40m).Error.ShouldBeOfType<InvalidKnownTaxError>();
        Know(f, 1, -1m, 1m, 40m).Error.ShouldBeOfType<InvalidKnownTaxError>();
        Know(f, 1, 1m, -1m, 40m).Error.ShouldBeOfType<InvalidKnownTaxError>();
        Know(f, 1, 1m, 1m, 100.1m).Error.ShouldBeOfType<InvalidKnownTaxError>();
        Know(f, 1, 1m, 1m, 1.00001m).Error.ShouldBeOfType<InvalidKnownTaxError>();
        f.Budget.SetKnownTax(PayslipId.NewId(), 1, Rand(1), Rand(1), 40m, null, January).Error.ShouldBeOfType<PayslipNotFoundError>();
        f.Budget.SetKnownTax(f.Payslip.Id, 1, Rand(1), Rand(1), 40m, f.Cash.Id, January).Error.ShouldBeOfType<InvalidKnownTaxError>();

        f.Payslip.KnownTaxes.ShouldBeEmpty();
        f.Payslip.KnownTaxLineId.ShouldBeNull();
    }

    [Test]
    public void WithSeveralTaxLinesOneIsChosenAndLaterKnownTaxesAreForIt()
    {
        Fixture f = NewFixture();
        Line second = AddPayslipLine(f.Budget, f.Payslip, "Second tax", PayslipKind.Tax);

        Know(f, 0, 15_000m, Taxable, 40m).Error.ShouldBeOfType<InvalidKnownTaxError>();
        f.Budget.SetKnownTax(f.Payslip.Id, 0, Rand(15_000), Rand(Taxable), 40m, second.Id, January).IsSuccess.ShouldBeTrue();

        Know(f, 3, 16_000m, Taxable, 40m).IsSuccess.ShouldBeTrue();
        f.Budget.SetKnownTax(f.Payslip.Id, 4, Rand(1), Rand(1), 40m, f.Tax.Id, January).Error.ShouldBeOfType<InvalidKnownTaxError>();
        Planned(second)[3].ShouldBe(16_000m);
        Planned(f.Tax)[3].ShouldBe(0m);
    }

    [Test]
    public void WithoutATaxLineOrWithAnEventOneItIsRefused()
    {
        Fixture f = NewFixture();
        Edit(f, f.Tax, new LineChanges(LineType: LineType.Event));
        Know(f, 0, 15_000m, Taxable, 40m).Error.ShouldBeOfType<EventLineCannotFollowError>();

        f.Budget.RemoveLine(f.Tax.Id, false, false, January);
        Know(f, 0, 15_000m, Taxable, 40m).Error.ShouldBeOfType<InvalidKnownTaxError>();
    }

    [Test]
    public void RemovingTheLastKnownTaxKeepsThePlanAsTypedAmounts()
    {
        Fixture f = NewFixture();
        Know(f, 0, 15_000m, Taxable, 40m);
        Know(f, 3, 16_000m, Taxable, 40m);

        f.Budget.RemoveKnownTax(f.Payslip.Id, 0, January).IsSuccess.ShouldBeTrue();
        Planned(f.Tax).ShouldAllBe(tax => tax == 16_000m);

        f.Budget.RemoveKnownTax(f.Payslip.Id, 3, May).IsSuccess.ShouldBeTrue();

        f.Payslip.KnownTaxLineId.ShouldBeNull();
        Planned(f.Tax).ShouldAllBe(tax => tax == 16_000m);
        f.Budget.Commit(6, [new LineAmount(f.Cash.Id, Rand(50_000))], May);
        Planned(f.Tax).ShouldAllBe(tax => tax == 16_000m);
        f.Budget.Commit(6, [new LineAmount(f.Tax.Id, Rand(17_000))], May).IsSuccess.ShouldBeTrue();
        f.Budget.RemoveKnownTax(f.Payslip.Id, 3, May).Error.ShouldBeOfType<KnownTaxNotFoundError>();
        f.Budget.RemoveKnownTax(PayslipId.NewId(), 3, May).Error.ShouldBeOfType<PayslipNotFoundError>();
    }

    [Test]
    public void ALineThatStopsBeingTaxedOrLeavesThePayslipMovesTheTaxAndNetPay()
    {
        Fixture f = NewFixture();
        Know(f, 0, 15_000m, Taxable, 40m);

        Edit(f, f.BeforeTax, new LineChanges(PayslipId: f.Payslip.Id, PayslipKind: PayslipKind.DeductionAfterTax));
        Planned(f.Tax).ShouldAllBe(tax => tax == 15_400m);

        f.Budget.RemoveLine(f.Allowance.Id, false, false, January).IsSuccess.ShouldBeTrue();
        Planned(f.Tax).ShouldAllBe(tax => tax == 13_600m);
        Planned(f.NetPay).ShouldAllBe(net => net == 45_000m - 1_000m - 13_600m);

        f.Budget.RemoveLine(f.Tax.Id, false, false, January).IsSuccess.ShouldBeTrue();
        f.Payslip.KnownTaxes.ShouldBeEmpty();
        Planned(f.NetPay).ShouldAllBe(net => net == 44_000m);
    }

    [Test]
    public void YearCopyCarriesTheLatestKnownTaxAsFromDecember()
    {
        Fixture f = NewFixture();
        SetTaxed(f, false);
        Know(f, 0, 15_000m, 48_500m, 40m);
        Know(f, 3, 16_000m, 48_500m, 45m);
        f.Budget.AddYearlyChange(f.Cash.Id, 7, 10m, null, January);

        BudgetAggregate next = f.Budget.CopyToNextYear().Value;

        Payslip payslip = next.Payslips.ShouldHaveSingleItem();
        KnownTax known = payslip.KnownTaxes.ShouldHaveSingleItem();
        (known.Month, known.Tax.Amount, known.TaxableIncome.Amount, known.TopRate).ShouldBe((0, 16_000m, 48_500m, 45m));
        Line tax = next.Lines.Single(l => l.Id == payslip.KnownTaxLineId);
        tax.CopiedFromLineId.ShouldBe(f.Tax.Id);
        next.Lines.Single(l => l.CopiedFromLineId == f.Contribution.Id).IsTaxed.ShouldBeFalse();
        decimal cash = Planned(next.Lines.Single(l => l.CopiedFromLineId == f.Cash.Id))[0];
        cash.ShouldBe(49_500m);
        Planned(tax)[0].ShouldBe(16_000m + (0.45m * 4_500m));
        Planned(next.Lines.Single(l => l.Id == payslip.NetPayLineId))[0].ShouldBe(cash + 4_500m - 1_000m - 18_025m);
    }

    [Test]
    public void TheTaxLineStopsFollowingInflationAndCannotFollowIt()
    {
        Fixture f = NewFixture();
        f.Budget.FollowInflation(f.Tax.Id, true).IsSuccess.ShouldBeTrue();

        Know(f, 0, 15_000m, 48_500m, 40m);

        f.Tax.FollowsInflation.ShouldBeFalse();
        f.Budget.FollowInflation(f.Tax.Id, true).Error.ShouldBeOfType<LineCannotFollowInflationError>();
        f.Budget.CopyToNextYear(inflationLines: [f.Tax.Id]).Error.ShouldBeOfType<LineCannotFollowInflationError>();
        f.Budget.PreviewInflation(5m).ShouldNotContain(preview => preview.Line.Id == f.Tax.Id);
    }

    [Test]
    public void ACorrectedInflationMovesTheTaxAndNetPayOfARaisedEarning()
    {
        Fixture f = NewFixture();
        Know(f, 0, 15_000m, 48_500m, 40m);
        BudgetAggregate next = f.Budget.CopyToNextYear(currentMonth: January, inflation: 5m, inflationLines: [f.Cash.Id]).Value;
        Line tax = next.Lines.Single(line => line.Name == "Tax");
        Planned(tax).ShouldAllBe(planned => planned == 16_700m);

        AppliedInflation applied = next.ApplyInflation(4.5m, January);

        Planned(tax).ShouldAllBe(planned => planned == 16_610m);
        Planned(next.Lines.Single(line => line.CopiedFromLineId == f.NetPay.Id)).ShouldAllBe(net => net == 47_025m + 4_500m - 1_000m - 16_610m);
        applied.LinesChanged.ShouldBe(3);
        applied.Difference.Amount.ShouldBe(135m * 12);
    }

    private static Result<KnownTax, BudgetError> Know(Fixture f, int month, decimal tax, decimal taxable, decimal rate, DateOnly? now = null) =>
        f.Budget.SetKnownTax(f.Payslip.Id, month, Rand(tax), Rand(taxable), rate, null, now ?? January);

    private static Result<Line, BudgetError> SetTaxed(Fixture f, bool taxed) => Edit(f, f.Contribution, new LineChanges(IsTaxed: taxed));

    private static Result<Line, BudgetError> Edit(Fixture f, Line line, LineChanges changes) =>
        f.Budget.EditLine(line.Id, changes, new HashSet<UserId> { Wilma }, new HashSet<BeneficiaryTagId>(), currentMonth: January);

    private static Percentage PercentOfGross(Fixture f, decimal rate) => Percentage.Create(rate, PercentageBase.OfPayslip(f.Payslip.Id)).Value;

    private static List<decimal> Planned(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.SingleOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Main job", Wilma, new HashSet<UserId> { Wilma }).Value;
        Fixture f = new(
            budget,
            payslip,
            AddPayslipLine(budget, payslip, "Cash", PayslipKind.Earning),
            AddPayslipLine(budget, payslip, "Allowance", PayslipKind.Earning),
            AddPayslipLine(budget, payslip, "Company medical", PayslipKind.CompanyContribution),
            AddPayslipLine(budget, payslip, "Pension", PayslipKind.DeductionBeforeTax),
            AddPayslipLine(budget, payslip, "Tax", PayslipKind.Tax));
        budget.Commit(
            1,
            [
                new LineAmount(f.Cash.Id, Rand(45_000)),
                new LineAmount(f.Allowance.Id, Rand(4_500)),
                new LineAmount(f.Contribution.Id, Rand(2_000)),
                new LineAmount(f.BeforeTax.Id, Rand(1_000))
            ],
            January).IsSuccess.ShouldBeTrue();
        return f;
    }

    private static Line AddPayslipLine(BudgetAggregate budget, Payslip payslip, string name, PayslipKind kind) => budget.AddLine(
        new NewLine(
            budget.Lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId,
            name,
            kind is PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense,
            LineType.Fixed,
            [],
            Beneficiary.ForMember(Wilma),
            PayslipId: payslip.Id,
            PayslipKind: kind),
        new HashSet<UserId> { Wilma },
        new HashSet<BeneficiaryTagId>()).Value;

    private sealed record Fixture(BudgetAggregate Budget, Payslip Payslip, Line Cash, Line Allowance, Line Contribution, Line BeforeTax, Line Tax)
    {
        public Line NetPay => Budget.Lines.Single(l => l.Id == Payslip.NetPayLineId);
    }
}
