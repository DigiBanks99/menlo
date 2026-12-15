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
/// Lines that plan a percentage of another line, or of a payslip's gross, with the current month pinned to May.
/// </summary>
public sealed class BudgetPercentageTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly January2027 = new(2027, 1, 1);

    [Test]
    public void ALineAtTenPercentOfAnotherPlansTenPercentEachOpenMonth()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(12_000))], May2027);

        Result<Line, BudgetError> set = Follow(f, f.Tithe, f.Rent, 10m);

        set.IsSuccess.ShouldBeTrue();
        f.Tithe.PlannedAmounts.Where(p => p.Month >= 5).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 1_200m);
        f.Tithe.PlannedAmounts.Where(p => p.Month < 5).ShouldAllBe(p => p.Amount.Amount == 0m);
        f.Tithe.Percentage!.Rate.ShouldBe(10m);
        f.Tithe.Percentage.Base.LineId.ShouldBe(f.Rent.Id);
    }

    [Test]
    public void AChangeToTheBaseFromJulyChangesTheLineFromJulyAndTheMonthsBeforeKeepTheirPlan()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(10_000))], May2027);
        Follow(f, f.Tithe, f.Rent, 10m);

        f.Budget.Commit(7, [new LineAmount(f.Rent.Id, Rand(20_000))], May2027);

        f.Tithe.PlannedAmounts.Where(p => p.Month is >= 5 and <= 6).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 1_000m);
        f.Tithe.PlannedAmounts.Where(p => p.Month >= 7).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 2_000m);
    }

    [Test]
    public void ALineThatFollowsALineThatFollowsAThirdChangesWithTheThirdInOneSave()
    {
        Fixture f = NewFixture();
        Line second = AddPlainLine(f, "Second");
        Line third = AddPlainLine(f, "Third");
        f.Budget.Commit(5, [new LineAmount(third.Id, Rand(1_000))], May2027);
        Follow(f, second, third, 50m);
        Follow(f, f.Tithe, second, 10m);
        f.Tithe.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(50m);

        f.Budget.Commit(5, [new LineAmount(third.Id, Rand(2_000))], May2027);

        second.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(1_000m);
        f.Tithe.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(100m);
    }

    [Test]
    public void ALineFollowsTheOrderInWhichItsBaseWasWorkedOutWhateverTheOrderTheBudgetHoldsThem()
    {
        Fixture f = NewFixture();
        Line later = AddPlainLine(f, "Later");
        Line follower = AddPlainLine(f, "Follower");
        Line root = AddPlainLine(f, "Root");
        Follow(f, later, follower, 50m);
        Follow(f, follower, root, 50m);

        f.Budget.Commit(5, [new LineAmount(root.Id, Rand(1_000))], May2027);

        follower.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(500m);
        later.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(250m);
    }

    [Test]
    public void AnOverrideOnAPercentageLineWinsInItsMonthAndTheOtherMonthsStillFollowTheBase()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(10_000))], May2027);
        Follow(f, f.Tithe, f.Rent, 10m);

        f.Budget.Override(f.Tithe.Id, 6, Rand(300), May2027);
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(20_000))], May2027);

        PlannedAmount june = f.Tithe.PlannedAmounts.Single(p => p.Month == 6);
        june.Amount.Amount.ShouldBe(300m);
        june.CalculatedAmount.Amount.ShouldBe(2_000m);
        f.Tithe.PlannedAmounts.Single(p => p.Month == 7).Amount.Amount.ShouldBe(2_000m);
    }

    [Test]
    public void AFollowerReadsItsBasesOverrideAsThatMonthsAmount()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(10_000))], May2027);
        Follow(f, f.Tithe, f.Rent, 10m);

        f.Budget.Override(f.Rent.Id, 6, Rand(5_000), May2027);

        f.Tithe.PlannedAmounts.Single(p => p.Month == 6).Amount.Amount.ShouldBe(500m);
        f.Tithe.PlannedAmounts.Single(p => p.Month == 7).Amount.Amount.ShouldBe(1_000m);
    }

    [Test]
    public void FrozenMonthsKeepTheirPlanWhenTheBaseOrThePercentageChanges()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Rent.Id, Rand(10_000))], January2027);
        f.Budget.SetPercentage(f.Tithe.Id, Pct(10m, f.Rent), January2027);

        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(20_000))], May2027);
        f.Budget.SetPercentage(f.Tithe.Id, Pct(20m, f.Rent), May2027);

        f.Tithe.PlannedAmounts.Where(p => p.Month <= 4).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 1_000m);
        f.Tithe.PlannedAmounts.Where(p => p.Month >= 5).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 4_000m);
    }

    [Test]
    public void ClearingThePercentageKeepsEachOpenMonthsPlanAsTypedAmountsWithEqualMonthsMerged()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(1, [new LineAmount(f.Rent.Id, Rand(10_000))], January2027);
        f.Budget.SetPercentage(f.Tithe.Id, Pct(10m, f.Rent), January2027);
        f.Budget.Commit(7, [new LineAmount(f.Rent.Id, Rand(20_000))], May2027);
        f.Budget.Override(f.Tithe.Id, 9, Rand(5), May2027);

        Result<Line, BudgetError> cleared = f.Budget.SetPercentage(f.Tithe.Id, null, May2027);

        cleared.IsSuccess.ShouldBeTrue();
        f.Tithe.Percentage.ShouldBeNull();
        f.Tithe.Changes.Where(c => c.Month >= 5).Select(c => (c.Month, c.Amount.Amount)).OrderBy(c => c.Month)
            .ShouldBe([(5, 1_000m), (7, 2_000m)]);
        f.Tithe.PlannedAmounts.Where(p => p.Month is >= 5 and <= 6).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 1_000m);
        f.Tithe.PlannedAmounts.Where(p => p.Month >= 7 && p.Month != 9).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 2_000m);
        f.Tithe.PlannedAmounts.Single(p => p.Month == 9).Amount.Amount.ShouldBe(5m);
        f.Tithe.PlannedAmounts.Where(p => p.Month <= 4).ShouldAllBe(p => p.Amount.Amount == 1_000m);

        // The base moves on without it, and it takes typed amounts again
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(50_000))], May2027);
        f.Tithe.PlannedAmounts.Single(p => p.Month == 7).Amount.Amount.ShouldBe(2_000m);
        f.Budget.Commit(8, [new LineAmount(f.Tithe.Id, Rand(7))], May2027).IsSuccess.ShouldBeTrue();
        f.Tithe.PlannedAmounts.Single(p => p.Month == 8).Amount.Amount.ShouldBe(7m);
    }

    [Test]
    public void ClearingDropsTheTypedLayersThatWouldMoveThePlanWhenTheLineTakesTypedAmountsAgain()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(10_000)), new LineAmount(f.Tithe.Id, Rand(100))], May2027);
        f.Budget.AddYearlyChange(f.Tithe.Id, 6, 10m, null, May2027);
        Follow(f, f.Tithe, f.Rent, 10m);

        f.Budget.SetPercentage(f.Tithe.Id, null, May2027);

        f.Tithe.YearlyChanges.ShouldBeEmpty();
        f.Tithe.PlannedAmounts.Where(p => p.Month >= 5).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 1_000m);
    }

    [Test]
    public void APercentageRateOutsideZeroToOneHundredOrWithTooManyDecimalsIsRefused()
    {
        foreach (decimal rate in new[] { -0.0001m, 100.0001m, 100.5m, 12.34567m })
        {
            Percentage.Create(rate, PercentageBase.OfLine(LineId.NewId())).Error.ShouldBeOfType<InvalidPercentageError>();
        }

        Percentage.Create(0m, PercentageBase.OfLine(LineId.NewId())).IsSuccess.ShouldBeTrue();
        Percentage.Create(100m, PercentageBase.OfLine(LineId.NewId())).IsSuccess.ShouldBeTrue();
        Percentage.Create(32.8002m, PercentageBase.OfLine(LineId.NewId())).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ABaseThatIsNotInTheBudgetIsRefused()
    {
        Fixture f = NewFixture();

        f.Budget.SetPercentage(f.Tithe.Id, Pct(10m, LineId.NewId()), May2027).Error.ShouldBeOfType<LineNotFoundError>();
        f.Budget.SetPercentage(f.Tithe.Id, Percentage.Create(10m, PercentageBase.OfPayslip(PayslipId.NewId())).Value, May2027)
            .Error.ShouldBeOfType<PayslipNotFoundError>();
        f.Budget.SetPercentage(LineId.NewId(), Pct(10m, f.Rent), May2027).Error.ShouldBeOfType<LineNotFoundError>();
        f.Tithe.Percentage.ShouldBeNull();
    }

    [Test]
    public void ALineThatFollowsItselfIsRefused()
    {
        Fixture f = NewFixture();

        Result<Line, BudgetError> set = f.Budget.SetPercentage(f.Tithe.Id, Pct(10m, f.Tithe), May2027);

        set.Error.ShouldBeOfType<PercentageCycleError>().Message.ShouldBe("Tithe can't follow itself.");
    }

    [Test]
    public void ALineThatItsBaseAlreadyFollowsIsRefusedWithTheChainNamed()
    {
        Fixture f = NewFixture();
        Follow(f, f.Rent, f.Tithe, 10m);

        Result<Line, BudgetError> set = f.Budget.SetPercentage(f.Tithe.Id, Pct(10m, f.Rent), May2027);

        set.Error.ShouldBeOfType<PercentageCycleError>().Message.ShouldBe("Rent follows Tithe, so Tithe can't follow Rent.");
        f.Tithe.Percentage.ShouldBeNull();
    }

    [Test]
    public void AChainOfThreeThatWouldCloseOnItselfIsRefused()
    {
        Fixture f = NewFixture();
        Line other = AddPlainLine(f, "Other");
        Follow(f, f.Rent, other, 10m);
        Follow(f, other, f.Tithe, 10m);

        Result<Line, BudgetError> set = f.Budget.SetPercentage(f.Tithe.Id, Pct(10m, f.Rent), May2027);

        set.Error.ShouldBeOfType<PercentageCycleError>().Message.ShouldBe("Rent follows Other, Other follows Tithe, so Tithe can't follow Rent.");
    }

    [Test]
    public void AnEarningThatFollowsItsPayslipsNetPayIsRefusedBecauseNetPayFollowsTheEarning()
    {
        Fixture f = NewFixture();

        Result<Line, BudgetError> set = f.Budget.SetPercentage(f.Earning.Id, Pct(10m, f.NetPay), May2027);

        set.Error.ShouldBeOfType<PercentageCycleError>().Message.ShouldBe("Main job net pay follows Earning of Main job, so Earning of Main job can't follow Main job net pay.");
    }

    [Test]
    public void AnEarningThatFollowsItsOwnPayslipsGrossIsRefused()
    {
        Fixture f = NewFixture();

        Result<Line, BudgetError> set = f.Budget.SetPercentage(f.Earning.Id, Percentage.Create(10m, PercentageBase.OfPayslip(f.Payslip.Id)).Value, May2027);

        set.Error.ShouldBeOfType<PercentageCycleError>().Message.ShouldBe("Main job gross follows Earning of Main job, so Earning of Main job can't follow Main job gross.");
    }

    [Test]
    public void ADeductionOfAPayslipThatFollowsItsOwnNetPayIsRefused()
    {
        Fixture f = NewFixture();

        Result<Line, BudgetError> set = f.Budget.SetPercentage(f.BeforeTax.Id, Pct(10m, f.NetPay), May2027);

        set.Error.ShouldBeOfType<PercentageCycleError>();
    }

    [Test]
    public void ALineOutsideThePayslipFollowsItsNetPayAfterTheTaxLinesHaveBeenWorkedOut()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000))], May2027);
        Follow(f, f.Tithe, f.NetPay, 10m);
        FollowGross(f, f.Tax, 25m);

        f.Tithe.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(3_000m);

        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(60_000))], May2027);

        f.Tax.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(15_000m);
        f.NetPay.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(45_000m);
        f.Tithe.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(4_500m);
    }

    [Test]
    public void ATaxLineThatFollowsItsPayslipsGrossPlansTheRateTimesTheGrossRoundedToTheCent()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(45_000.55m)), new LineAmount(f.Contribution.Id, Rand(6_000))], May2027);

        Result<Line, BudgetError> set = FollowGross(f, f.Tax, 18.3333m);

        set.IsSuccess.ShouldBeTrue();
        f.Tax.PlannedAmounts.Where(p => p.Month >= 5).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 8_250.09m);
    }

    [Test]
    public void ACommitToAnEarningsLineFromJulyChangesTaxAndNetPayFromJuly()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000))], May2027);
        FollowGross(f, f.Tax, 25m);

        f.Budget.Commit(7, [new LineAmount(f.Earning.Id, Rand(50_000))], May2027);

        f.Tax.PlannedAmounts.Where(p => p.Month is >= 5 and <= 6).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 10_000m);
        f.Tax.PlannedAmounts.Where(p => p.Month >= 7).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 12_500m);
        f.NetPay.PlannedAmounts.Where(p => p.Month is >= 5 and <= 6).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 30_000m);
        f.NetPay.PlannedAmounts.Where(p => p.Month >= 7).Select(p => p.Amount.Amount).ShouldAllBe(a => a == 37_500m);
    }

    [Test]
    public void ALineOutsideAPayslipCanFollowItsGrossAndFollowsWhenAnEarningChanges()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000))], May2027);
        Follow(f, f.Tithe, f.Payslip, 10m);

        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(50_000))], May2027);

        f.Tithe.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(5_000m);
    }

    [Test]
    public void OnlyEarningsMakeUpTheGross()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(10_000)), new LineAmount(f.Contribution.Id, Rand(5_000)), new LineAmount(f.BeforeTax.Id, Rand(2_000))], May2027);

        FollowGross(f, f.Tax, 10m);

        f.Tax.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(1_000m);
    }

    [Test]
    public void AnEventLineCantFollowButCanBeFollowedAndTheFollowerPlansOnlyInTheEventsMonths()
    {
        Fixture f = NewFixture();
        Line service = AddPlainLine(f, "Service", LineType.Event);
        f.Budget.SetEventAmount(service.Id, 6, Rand(2_000), May2027);
        f.Budget.SetEventAmount(service.Id, 10, Rand(3_000), May2027);

        Result<Line, BudgetError> asFollower = f.Budget.SetPercentage(service.Id, Pct(10m, f.Rent), May2027);
        Follow(f, f.Tithe, service, 10m);

        asFollower.Error.ShouldBeOfType<EventLineCannotFollowError>();
        f.Tithe.PlannedAmounts.Where(p => p.Month >= 5).ToDictionary(p => p.Month, p => p.Amount.Amount)
            .ShouldBe(new Dictionary<int, decimal>
            {
                [5] = 0m,
                [6] = 200m,
                [7] = 0m,
                [8] = 0m,
                [9] = 0m,
                [10] = 300m,
                [11] = 0m,
                [12] = 0m
            });
    }

    [Test]
    public void APayslipsNetPayCantFollowAnotherLine()
    {
        Fixture f = NewFixture();

        f.Budget.SetPercentage(f.NetPay.Id, Pct(10m, f.Rent), May2027).Error.ShouldBeOfType<NetPayCannotFollowError>();
    }

    [Test]
    public void APercentageLineRefusesCommitsAndEveryOtherChangeToItsAmount()
    {
        Fixture f = NewFixture();
        Trigger trigger = f.Budget.AddTrigger("New job", 8, May2027).Value;
        Follow(f, f.Tithe, f.Rent, 10m);

        f.Budget.Commit(5, [new LineAmount(f.Tithe.Id, Rand(1))], May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Budget.AddYearlyChange(f.Tithe.Id, 6, 10m, null, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Budget.AddSeasonalVariation(f.Tithe.Id, [6], 10m, null, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Budget.AddConditionalChange(f.Tithe.Id, trigger.Id, 10m, null, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
        f.Tithe.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 0m);
        new LineIsCalculatedError(f.Tithe.Id).Message.ShouldContain("worked out from its base");
    }

    [Test]
    public void APercentageLineRefusesAProposalsChangeWhenItIsStaged()
    {
        Fixture f = NewFixture();
        Follow(f, f.Tithe, f.Rent, 10m);
        Proposal proposal = f.Budget.CreateProposal("Cut tithe").Value;
        Trigger trigger = f.Budget.AddTrigger("New school", 8, May2027).Value;

        Result<ProposalChange, BudgetError> dated = f.Budget.StageDatedChange(proposal.Id, f.Tithe.Id, 6, Rand(100));
        Result<ProposalChange, BudgetError> conditional = f.Budget.StageConditionalChange(proposal.Id, f.Tithe.Id, trigger.Id, 10m, null);

        dated.Error.ShouldBeOfType<LineIsCalculatedError>();
        conditional.Error.ShouldBeOfType<LineIsCalculatedError>();
        proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void APreviewedRaiseToAnEarningsLineChangesTaxNetPayAndATithePercentageFromJulyAndStoresNothing()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000))], May2027);
        FollowGross(f, f.Tax, 25m);
        Follow(f, f.Tithe, f.NetPay, 10m);
        Proposal raise = f.Budget.CreateProposal("Raise").Value;
        f.Budget.StageDatedChange(raise.Id, f.Earning.Id, 7, Rand(50_000));

        PlanPreview preview = f.Budget.Preview([raise.Id], May2027).Value;

        PreviewedLine Of(Line line) => preview.Lines.Single(l => l.Id == line.Id);
        Of(f.Earning).Months[7].Amount.Amount.ShouldBe(50_000m);
        Of(f.Tax).Months.Where(m => m.Month >= 5).Select(m => m.Amount.Amount).ShouldBe([10_000m, 10_000m, 12_500m, 12_500m, 12_500m, 12_500m, 12_500m, 12_500m]);
        Of(f.NetPay).Months.Where(m => m.Month >= 5).Select(m => m.Amount.Amount).ShouldBe([30_000m, 30_000m, 37_500m, 37_500m, 37_500m, 37_500m, 37_500m, 37_500m]);
        Of(f.Tithe).Months.Where(m => m.Month >= 5).Select(m => m.Amount.Amount).ShouldBe([3_000m, 3_000m, 3_750m, 3_750m, 3_750m, 3_750m, 3_750m, 3_750m]);
        Of(f.Tithe).Months.Where(m => m.IsProposed).Select(m => m.Month).ShouldBe([7, 8, 9, 10, 11, 12]);
        Of(f.Tithe).Months.ShouldAllBe(m => m.Month < 5 || m.StoredAmount.Amount == 3_000m);
        f.Tithe.PlannedAmounts.Where(p => p.Month >= 5).ShouldAllBe(p => p.Amount.Amount == 3_000m);
        f.Tax.PlannedAmounts.Where(p => p.Month >= 5).ShouldAllBe(p => p.Amount.Amount == 10_000m);
        f.Earning.PlannedAmounts.Where(p => p.Month >= 5).ShouldAllBe(p => p.Amount.Amount == 40_000m);
    }

    [Test]
    public void AChainOfThreeFollowsInThePreviewAndAnOverrideOnAFollowerStillWinsInItsMonth()
    {
        Fixture f = NewFixture();
        Line second = AddPlainLine(f, "Second");
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(10_000))], May2027);
        Follow(f, second, f.Rent, 50m);
        Follow(f, f.Tithe, second, 10m);
        f.Budget.Override(f.Tithe.Id, 8, Rand(7), May2027);
        Proposal raise = f.Budget.CreateProposal("Raise").Value;
        f.Budget.StageDatedChange(raise.Id, f.Rent.Id, 6, Rand(20_000));

        PlanPreview preview = f.Budget.Preview([raise.Id], May2027).Value;

        PreviewedLine tithe = preview.Lines.Single(l => l.Id == f.Tithe.Id);
        preview.Lines.Single(l => l.Id == second.Id).Months[5].Amount.Amount.ShouldBe(10_000m);
        tithe.Months[4].Amount.Amount.ShouldBe(500m);
        tithe.Months[5].Amount.Amount.ShouldBe(1_000m);
        tithe.Months[7].Amount.Amount.ShouldBe(7m);
        tithe.Months[7].CalculatedAmount!.Value.Amount.ShouldBe(1_000m);
        tithe.Months[8].Amount.Amount.ShouldBe(1_000m);
    }

    [Test]
    public void APreviewLeavesOutAFollowerWhoseAmountsDoNotChange()
    {
        Fixture f = NewFixture();
        Line other = AddPlainLine(f, "Other");
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(10_000))], May2027);
        Follow(f, f.Tithe, f.Rent, 10m);
        Proposal proposal = f.Budget.CreateProposal("Other").Value;
        f.Budget.StageDatedChange(proposal.Id, other.Id, 6, Rand(100));

        PlanPreview preview = f.Budget.Preview([proposal.Id], May2027).Value;

        preview.Lines.Select(l => l.Id).ShouldBe([other.Id]);
    }

    [Test]
    public void AnotherLineOfTheSamePayslipStillTakesAProposalsChanges()
    {
        Fixture f = NewFixture();
        FollowGross(f, f.Tax, 10m);
        Proposal proposal = f.Budget.CreateProposal("Raise").Value;
        Trigger trigger = f.Budget.AddTrigger("New school", 8, May2027).Value;

        f.Budget.StageDatedChange(proposal.Id, f.Earning.Id, 6, Rand(100)).IsSuccess.ShouldBeTrue();
        f.Budget.StageConditionalChange(proposal.Id, f.Earning.Id, trigger.Id, 10m, null).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ALineThatOtherLinesFollowCantBeRemovedAndTheRefusalNamesThem()
    {
        Fixture f = NewFixture();
        Line other = AddPlainLine(f, "Other");
        Follow(f, f.Tithe, f.Rent, 10m);
        Follow(f, other, f.Rent, 5m);

        UnitResult<BudgetError> removed = f.Budget.RemoveLine(f.Rent.Id, hasPayments: false, hasFrozenPlannedAmount: false);

        removed.Error.ShouldBeOfType<LineHasFollowersError>().Message.ShouldBe("Tithe and Other follow Rent. Change or clear their percentages first.");
        f.Budget.Lines.ShouldContain(f.Rent);
        f.Budget.SetPercentage(f.Tithe.Id, null, May2027).IsSuccess.ShouldBeTrue();
        f.Budget.SetPercentage(other.Id, null, May2027).IsSuccess.ShouldBeTrue();
        f.Budget.RemoveLine(f.Rent.Id, false, false).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ASingleFollowerIsNamedInTheSingular()
    {
        Fixture f = NewFixture();
        Follow(f, f.Tithe, f.NetPay, 10m);

        UnitResult<BudgetError> removed = f.Budget.RemoveLine(f.NetPay.Id, false, false);

        removed.Error.ShouldBeOfType<LineHasFollowersError>().Message.ShouldBe("Tithe follows Main job net pay. Change or clear its percentage first.");
    }

    [Test]
    public void APayslipThatLinesOutsideItFollowCantBeRemoved()
    {
        Fixture f = NewFixture();
        Follow(f, f.Tithe, f.Payslip, 10m);
        foreach (Line line in new[] { f.Earning, f.Contribution, f.BeforeTax, f.Tax })
        {
            f.Budget.RemoveLine(line.Id, false, false).IsSuccess.ShouldBeTrue();
        }

        UnitResult<BudgetError> removed = f.Budget.RemovePayslip(f.Payslip.Id, false, false);

        removed.Error.ShouldBeOfType<LineHasFollowersError>().Message.ShouldBe("Tithe follows Main job gross. Change or clear its percentage first.");
        f.Budget.Payslips.ShouldContain(f.Payslip);
    }

    [Test]
    public void YearCopyPointsALineBaseAndAPayslipBaseAtNextYearsCopiesAtTheSameRate()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Earning.Id, Rand(40_000)), new LineAmount(f.Rent.Id, Rand(8_000))], May2027);
        FollowGross(f, f.Tax, 25m);
        Follow(f, f.Tithe, f.Rent, 10m);
        Line ofGross = AddPlainLine(f, "Of gross");
        Follow(f, ofGross, f.Payslip, 5m);

        BudgetAggregate next = f.Budget.CopyToNextYear().Value;

        Line Copy(Line line) => next.Lines.Single(l => l.CopiedFromLineId == line.Id);
        Payslip nextPayslip = next.Payslips.Single();
        Copy(f.Tax).Percentage.ShouldBe(Percentage.Create(25m, PercentageBase.OfPayslip(nextPayslip.Id)).Value);
        Copy(f.Tithe).Percentage.ShouldBe(Percentage.Create(10m, PercentageBase.OfLine(Copy(f.Rent).Id)).Value);
        Copy(ofGross).Percentage.ShouldBe(Percentage.Create(5m, PercentageBase.OfPayslip(nextPayslip.Id)).Value);
        Copy(f.Tax).PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 10_000m);
        Copy(f.Tithe).PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 800m);
        Copy(ofGross).PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 2_000m);
        next.Lines.Single(l => l.Id == nextPayslip.NetPayLineId).PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 30_000m);
    }

    [Test]
    public void ALineMovedIntoAPayslipItsNetPayFollowsIsRefusedWhenThatClosesAChain()
    {
        Fixture f = NewFixture();
        Follow(f, f.Tithe, f.NetPay, 10m);

        Result<Line, BudgetError> edited = f.Budget.EditLine(
            f.Tithe.Id,
            new LineChanges(PayslipId: f.Payslip.Id, PayslipKind: PayslipKind.DeductionAfterTax),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>());

        edited.Error.ShouldBeOfType<PercentageCycleError>();
        f.Tithe.PayslipId.ShouldBeNull();
    }

    [Test]
    public void EditingALineCanSetAndClearItsPercentage()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(10_000))], May2027);

        Result<Line, BudgetError> set = f.Budget.EditLine(
            f.Tithe.Id,
            new LineChanges(Percentage: new PercentageChange(Pct(10m, f.Rent))),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>(),
            currentMonth: May2027);
        decimal planned = f.Tithe.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount;
        Result<Line, BudgetError> cleared = f.Budget.EditLine(
            f.Tithe.Id,
            new LineChanges(Percentage: new PercentageChange(null)),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>(),
            currentMonth: May2027);

        set.IsSuccess.ShouldBeTrue();
        planned.ShouldBe(1_000m);
        cleared.IsSuccess.ShouldBeTrue();
        f.Tithe.Percentage.ShouldBeNull();
        f.Tithe.PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(1_000m);
    }

    [Test]
    public void AnEventLineIsRefusedAPercentageWhenItsTypeChangesToEventToo()
    {
        Fixture f = NewFixture();
        Follow(f, f.Tithe, f.Rent, 10m);

        Result<Line, BudgetError> edited = f.Budget.EditLine(
            f.Tithe.Id,
            new LineChanges(LineType: LineType.Event),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>());

        edited.Error.ShouldBeOfType<EventLineCannotFollowError>();
    }

    [Test]
    public void SettingTheSamePercentageAgainChangesNothing()
    {
        Fixture f = NewFixture();
        Follow(f, f.Tithe, f.Rent, 10m);
        f.Budget.ClearDomainEvents();

        f.Budget.SetPercentage(f.Tithe.Id, Pct(10m, f.Rent), May2027).IsSuccess.ShouldBeTrue();

        f.Budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ALineMayFollowAnotherLineAndAPayslipsGrossButNotItselfOrALineThatFollowsIt()
    {
        Fixture f = NewFixture();
        Follow(f, f.Rent, f.Tithe, 10m);

        f.Budget.CanFollow(f.Tithe.Id, PercentageBase.OfPayslip(f.Payslip.Id)).ShouldBeTrue();
        f.Budget.CanFollow(f.Tithe.Id, PercentageBase.OfLine(f.NetPay.Id)).ShouldBeTrue();
        f.Budget.CanFollow(f.Tithe.Id, PercentageBase.OfLine(f.Tithe.Id)).ShouldBeFalse();
        f.Budget.CanFollow(f.Tithe.Id, PercentageBase.OfLine(f.Rent.Id)).ShouldBeFalse();
    }

    [Test]
    public void AnEventLineAndANetPayLineCanFollowNothing()
    {
        Fixture f = NewFixture();
        Line service = AddPlainLine(f, "Service", LineType.Event);

        f.Budget.CanFollow(service.Id, PercentageBase.OfLine(f.Rent.Id)).ShouldBeFalse();
        f.Budget.CanFollow(f.NetPay.Id, PercentageBase.OfLine(f.Rent.Id)).ShouldBeFalse();
    }

    [Test]
    public void APreviewWorksOutWhatTheLineWouldPlanAndChangesNothing()
    {
        Fixture f = NewFixture();
        f.Budget.Commit(5, [new LineAmount(f.Rent.Id, Rand(12_345.67m))], May2027);

        Result<Money, BudgetError> preview = f.Budget.PreviewPercentage(f.Tithe.Id, Pct(10m, f.Rent), 5);

        preview.Value.Amount.ShouldBe(1_234.57m);
        f.Tithe.Percentage.ShouldBeNull();
        f.Tithe.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 0m);
    }

    [Test]
    public void APreviewIsRefusedWhenTheLineCantFollowTheBase()
    {
        Fixture f = NewFixture();
        Follow(f, f.Rent, f.Tithe, 10m);

        Result<Money, BudgetError> preview = f.Budget.PreviewPercentage(f.Tithe.Id, Pct(10m, f.Rent), 5);

        preview.Error.ShouldBeOfType<PercentageCycleError>();
    }

    private static Result<Line, BudgetError> Follow(Fixture f, Line line, Line @base, decimal rate) =>
        f.Budget.SetPercentage(line.Id, Pct(rate, @base), May2027);

    private static Result<Line, BudgetError> Follow(Fixture f, Line line, Payslip @base, decimal rate) =>
        f.Budget.SetPercentage(line.Id, Percentage.Create(rate, PercentageBase.OfPayslip(@base.Id)).Value, May2027);

    private static Result<Line, BudgetError> FollowGross(Fixture f, Line line, decimal rate) => Follow(f, line, f.Payslip, rate);

    private static Percentage Pct(decimal rate, Line @base) => Pct(rate, @base.Id);

    private static Percentage Pct(decimal rate, LineId @base) => Percentage.Create(rate, PercentageBase.OfLine(@base)).Value;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Line AddPlainLine(Fixture f, string name, LineType lineType = LineType.Fixed) => f.Budget.AddLine(
        new NewLine(
            f.NetPay.CategoryId,
            name,
            LineDirection.Expense,
            lineType,
            [new Payer(Wilma, 100)],
            Beneficiary.ForMember(Wilma)),
        new HashSet<UserId> { Wilma },
        new HashSet<BeneficiaryTagId>()).Value;

    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Payslip payslip = budget.AddPayslip("Main job", Wilma, new HashSet<UserId> { Wilma }).Value;
        Line earning = AddPayslipLine(budget, payslip, PayslipKind.Earning);
        Line contribution = AddPayslipLine(budget, payslip, PayslipKind.CompanyContribution);
        Line beforeTax = AddPayslipLine(budget, payslip, PayslipKind.DeductionBeforeTax);
        Line tax = AddPayslipLine(budget, payslip, PayslipKind.Tax);
        Fixture f = new(budget, payslip, earning, contribution, beforeTax, tax, null!, null!);
        Line rent = AddPlainLine(f, "Rent");
        Line tithe = AddPlainLine(f, "Tithe");
        return f with { Rent = rent, Tithe = tithe };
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

    private sealed record Fixture(BudgetAggregate Budget, Payslip Payslip, Line Earning, Line Contribution, Line BeforeTax, Line Tax, Line Rent, Line Tithe)
    {
        public Line NetPay => Budget.Lines.Single(l => l.Id == Payslip.NetPayLineId);
    }
}
