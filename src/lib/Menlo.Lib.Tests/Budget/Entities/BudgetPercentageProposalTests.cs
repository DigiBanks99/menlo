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
/// A line's percentage staged into a proposal: staged, previewed as the plan would work it out, blocked when lines would
/// follow each other round, committed and carried by year copy, with the current month pinned to May 2027.
/// </summary>
public sealed class BudgetPercentageProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    // ---- staging

    [Test]
    public void APercentageIsStagedAndAnotherOrAClearReplacesIt()
    {
        Fixture f = NewFixture();

        ProposalChange first = Stage(f, f.Gift, Pct(10m, f.Rent)).Value;
        ProposalChange again = Stage(f, f.Gift, PctOfGross(5m, f)).Value;

        again.Id.ShouldBe(first.Id);
        f.Proposal.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.PercentageChange),
            c => c.LineId.ShouldBe(f.Gift.Id),
            c => c.Percentage.ShouldBe(PctOfGross(5m, f)),
            c => c.Month.ShouldBeNull());
        f.Gift.Percentage.ShouldBeNull();

        Stage(f, f.Gift, null).Value.Id.ShouldBe(first.Id);
        f.Proposal.Changes.ShouldHaveSingleItem().Percentage.ShouldBeNull();
    }

    [Test]
    public void APercentageIsRefusedForTheReasonsThePlansOwnIs()
    {
        Fixture f = NewFixture();
        LineId party = StageNew(f, "Party", LineType.Event);
        LineId gym = StageNew(f, "Gym");
        Proposal other = f.Budget.CreateProposal("Other").Value;

        f.Budget.StagePercentage(ProposalId.NewId(), f.Gift.Id, Pct(10m, f.Rent)).Error.ShouldBeOfType<ProposalNotFoundError>();
        f.Budget.StagePercentage(f.Proposal.Id, LineId.NewId(), Pct(10m, f.Rent)).Error.ShouldBeOfType<LineNotFoundError>();
        f.Budget.StagePercentage(f.Proposal.Id, LineId.NewId(), null).Error.ShouldBeOfType<LineNotFoundError>();
        Stage(f, f.Gift, Pct(10m, LineId.NewId())).Error.ShouldBeOfType<LineNotFoundError>();
        Stage(f, f.Gift, Percentage.Create(10m, PercentageBase.OfPayslip(PayslipId.NewId())).Value).Error.ShouldBeOfType<PayslipNotFoundError>();
        Stage(f, f.Service, Pct(10m, f.Rent)).Error.ShouldBeOfType<EventLineCannotFollowError>();
        f.Budget.StagePercentage(f.Proposal.Id, party, Pct(10m, f.Rent)).Error.ShouldBeOfType<EventLineCannotFollowError>();
        Stage(f, f.NetPay, Pct(10m, f.Rent)).Error.ShouldBeOfType<NetPayCannotFollowError>();
        Stage(f, f.Gift, Pct(10m, f.Gift)).Error.ShouldBeOfType<PercentageCycleError>();

        // A new line is only known in its own proposal
        f.Budget.StagePercentage(other.Id, f.Gift.Id, Pct(10m, gym)).Error.ShouldBeOfType<LineNotFoundError>();
        f.Proposal.Changes.ShouldAllBe(c => c.Kind == ProposalChangeKind.NewLine);
    }

    [Test]
    public void ALoopIsLookedForWithTheProposalsOwnPercentagesOnTopOfThePlan()
    {
        Fixture f = NewFixture();
        LineId gym = StageNew(f, "Gym");
        f.Budget.StagePercentage(f.Proposal.Id, gym, Pct(10m, f.Gift)).IsSuccess.ShouldBeTrue();

        // Tithe follows Rent in the plan
        PercentageCycleError stored = Stage(f, f.Rent, Pct(10m, f.Tithe)).Error.ShouldBeOfType<PercentageCycleError>();
        PercentageCycleError staged = Stage(f, f.Gift, Pct(10m, gym)).Error.ShouldBeOfType<PercentageCycleError>();
        Stage(f, f.Tithe, null).IsSuccess.ShouldBeTrue();
        Stage(f, f.Rent, Pct(10m, f.Tithe)).IsSuccess.ShouldBeTrue();

        stored.Message.ShouldBe("Tithe follows Rent, so Rent can't follow Tithe.");
        staged.Message.ShouldBe("Gym follows Gift, so Gift can't follow Gym.");
    }

    [Test]
    public void ATypedAmountIsRefusedOnALineTheProposalMakesAPercentageAndAllowedOnOneItClears()
    {
        Fixture f = NewFixture();
        TriggerId trigger = f.Budget.AddTrigger("Raise", 9, May2027).Value.Id;
        Stage(f, f.Gift, Pct(10m, f.Rent));

        Refusals(f.Gift.Id).ShouldAllBe(e => e is LineIsCalculatedError);
        Refusals(f.Tithe.Id).ShouldAllBe(e => e is LineIsCalculatedError);
        f.Budget.StageOverride(f.Proposal.Id, f.Gift.Id, 9, Rand(1), May2027).IsSuccess.ShouldBeTrue();
        Stage(f, f.Tithe, null);
        Refusals(f.Tithe.Id).ShouldAllBe(e => e == null);

        BudgetError?[] Refusals(LineId line) =>
        [
            ErrorOf(f.Budget.StageDatedChange(f.Proposal.Id, line, 6, Rand(100))),
            ErrorOf(f.Budget.StageYearlyChange(f.Proposal.Id, line, 6, 10m, null, May2027)),
            ErrorOf(f.Budget.StageSeasonalVariation(f.Proposal.Id, line, [6], 10m, null, May2027)),
            ErrorOf(f.Budget.StageConditionalChange(f.Proposal.Id, line, trigger, 10m, null))
        ];

        static BudgetError? ErrorOf(Result<ProposalChange, BudgetError> result) => result.IsFailure ? result.Error : null;
    }

    // ---- preview

    [Test]
    public void SettingChangingAndClearingPreviewWhatDoingItInThePlanGives()
    {
        Fixture staged = Layered();
        Fixture direct = Layered();
        Stage(staged, staged.Rent, PctOfGross(20m, staged));
        Stage(staged, staged.Tax, PctOfGross(30m, staged));
        Stage(staged, staged.Tithe, Pct(12.5m, staged.Rent));
        direct.Budget.SetPercentage(direct.Rent.Id, PctOfGross(20m, direct), May2027).IsSuccess.ShouldBeTrue();
        direct.Budget.SetPercentage(direct.Tax.Id, PctOfGross(30m, direct), May2027).IsSuccess.ShouldBeTrue();
        direct.Budget.SetPercentage(direct.Tithe.Id, Pct(12.5m, direct.Rent), May2027).IsSuccess.ShouldBeTrue();

        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], May2027).Value;

        // Net pay follows the payslip's tax
        foreach (Line line in new[] { direct.Rent, direct.Tax, direct.Tithe, direct.NetPay })
        {
            AmountsOf(Previewed(preview, line.Name)).ShouldBe(StoredOf(line), line.Name);
        }

        Previewed(preview, "Rent").ShouldSatisfyAllConditions(
            l => l.Percentage.ShouldBe(PctOfGross(20m, staged)),
            l => l.Months[8].Amount.ShouldBe(Rand(1)),
            l => l.Months[8].CalculatedAmount.ShouldBe(Rand(6_000)),
            l => l.Months[8].Layers.ShouldContain(PlanLayer.Percentage),
            l => l.Months[3].IsProposed.ShouldBeFalse(),
            l => l.Months[3].Layers.ShouldNotContain(PlanLayer.Percentage));
        Previewed(preview, "Tithe").Months[4].Amount.ShouldBe(Rand(750));
        staged.Rent.Percentage.ShouldBeNull();

        // Rent rises in July and is overridden in September
        static Fixture Layered()
        {
            Fixture f = NewFixture();
            f.Budget.AddYearlyChange(f.Rent.Id, 7, 10m, null, May2027).IsSuccess.ShouldBeTrue();
            f.Budget.Override(f.Rent.Id, 9, Rand(1), May2027).IsSuccess.ShouldBeTrue();
            return f;
        }
    }

    [Test]
    public void AClearedLineKeepsWhatItPlansAsTypedAmountsWithTheProposalsOtherChangesOnTop()
    {
        Fixture staged = NewFixture();
        Fixture direct = NewFixture();
        Stage(staged, staged.Tithe, null);
        staged.Budget.StageDatedChange(staged.Proposal.Id, staged.Rent.Id, 6, Rand(9_000)).IsSuccess.ShouldBeTrue();
        staged.Budget.StageYearlyChange(staged.Proposal.Id, staged.Tithe.Id, 8, null, Rand(50), May2027).IsSuccess.ShouldBeTrue();
        direct.Budget.SetPercentage(direct.Tithe.Id, null, May2027);
        direct.Budget.AddYearlyChange(direct.Tithe.Id, 8, null, Rand(50), May2027);

        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], May2027).Value;

        PreviewedLine tithe = Previewed(preview, "Tithe");
        tithe.Percentage.ShouldBeNull();
        AmountsOf(tithe).ShouldBe([0m, 0m, 0m, 0m, 500m, 500m, 500m, 550m, 550m, 550m, 550m, 550m]);
        AmountsOf(tithe).ShouldBe(StoredOf(direct.Tithe));
        tithe.Months[7].Layers.ShouldBe([PlanLayer.Baseline, PlanLayer.YearlyChange]);
        ItShouldCommitWhatThePreviewShowed(staged, preview);
    }

    [Test]
    public void ANewLineCanFollowALineAndALineCanFollowANewLine()
    {
        Fixture f = NewFixture();
        LineId school = StageNew(f, "School");
        LineId extras = StageNew(f, "Extras");
        f.Budget.StagePercentage(f.Proposal.Id, extras, Pct(10m, school)).IsSuccess.ShouldBeTrue();
        Stage(f, f.Rent, Pct(50m, extras)).IsSuccess.ShouldBeTrue();
        f.Budget.StageDatedChange(f.Proposal.Id, school, 6, Rand(4_000)).IsSuccess.ShouldBeTrue();
        f.Budget.StageOverride(f.Proposal.Id, extras, 8, Rand(1_000), May2027).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        Previewed(preview, "Extras").ShouldSatisfyAllConditions(
            l => l.IsNew.ShouldBeTrue(),
            l => l.Percentage.ShouldBe(Pct(10m, school)),
            l => l.Months[6].Layers.ShouldBe([PlanLayer.Percentage]),
            l => l.Months[7].CalculatedAmount.ShouldBe(Rand(400)));
        AmountsOf(Previewed(preview, "Rent")).Skip(4).ShouldBe([0m, 200m, 200m, 500m, 200m, 200m, 200m, 200m]);
        AmountsOf(Previewed(preview, "Tithe")).Skip(4).ShouldBe([0m, 20m, 20m, 50m, 20m, 20m, 20m, 20m]);
        preview.Lines.TakeLast(2).Select(l => l.Name).ShouldBe(["School", "Extras"]);
        ItShouldCommitWhatThePreviewShowed(f, preview);
        Line added = f.Budget.Lines.Single(l => l.Name == "Extras");
        added.Percentage.ShouldBe(Pct(10m, f.Budget.Lines.Single(l => l.Name == "School")));
        f.Rent.Percentage.ShouldBe(Pct(50m, added));
    }

    [Test]
    public void AnAmountTypedBeforeTheLineBecameAPercentageStaysBeneathIt()
    {
        Fixture f = NewFixture();
        f.Budget.StageDatedChange(f.Proposal.Id, f.Gift.Id, 6, Rand(70)).IsSuccess.ShouldBeTrue();
        Stage(f, f.Gift, Pct(10m, f.Rent)).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        AmountsOf(Previewed(preview, "Gift")).Skip(4).ShouldAllBe(a => a == 500m);
        ItShouldCommitWhatThePreviewShowed(f, preview);
    }

    [Test]
    public void ThePercentageFormReadsThePlanWithTheProposalOnTop()
    {
        Fixture f = NewFixture();
        LineId gym = StageNew(f, "Gym");
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rent.Id, 5, Rand(8_000));
        Stage(f, f.Gift, Pct(10m, f.Rent));

        f.Budget.CanFollowIn(f.Proposal.Id, gym, PercentageBase.OfLine(f.Gift.Id)).ShouldBeTrue();
        f.Budget.CanFollowIn(f.Proposal.Id, f.Rent.Id, PercentageBase.OfLine(f.Gift.Id)).ShouldBeFalse();
        f.Budget.CanFollow(f.Rent.Id, PercentageBase.OfLine(f.Gift.Id)).ShouldBeTrue();
        f.Budget.CanFollowIn(ProposalId.NewId(), f.Rent.Id, PercentageBase.OfPayslip(f.Payslip.Id)).ShouldBeFalse();
        f.Budget.PreviewPercentageIn(f.Proposal.Id, gym, Pct(50m, f.Gift), 5, May2027).Value.ShouldBe(Rand(400));
        f.Budget.PreviewPercentageIn(f.Proposal.Id, gym, Pct(50m, f.Service), 5, May2027).Value.ShouldBe(Rand(0));
        f.Budget.PreviewPercentageIn(f.Proposal.Id, f.Rent.Id, Pct(50m, f.Gift), 5, May2027).Error.ShouldBeOfType<PercentageCycleError>();
        f.Budget.PreviewPercentageIn(ProposalId.NewId(), gym, Pct(50m, f.Gift), 5, May2027).Error.ShouldBeOfType<ProposalNotFoundError>();
    }

    // ---- conflicts

    [Test]
    public void APercentageClashesWithAnyAmountOnTheLineButNotWithWhoPays()
    {
        Fixture f = NewFixture();
        Proposal amount = f.Budget.CreateProposal("Amount").Value;
        Proposal payers = f.Budget.CreateProposal("Payers").Value;
        Stage(f, f.Gift, Pct(10m, f.Rent));
        f.Budget.StageOverride(amount.Id, f.Gift.Id, 9, Rand(1), May2027);
        f.Budget.StagePayersChange(payers.Id, f.Gift.Id, 5, [new Payer(Anna, 100)], Members);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, amount.Id, payers.Id], May2027).Value;

        preview.Proposals.Select(p => p.IsBlocked).ShouldBe([false, true, false]);
        preview.Proposals[1].Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.Months.ShouldBe([9]),
            c => c.IsLoop.ShouldBeFalse());
    }

    [Test]
    public void TwoProposalsThatMakeALoopTogetherBlockTheSecond()
    {
        Fixture f = NewFixture();
        Proposal harmless = f.Budget.CreateProposal("Harmless").Value;
        Proposal second = f.Budget.CreateProposal("Second").Value;
        f.Budget.StagePercentage(harmless.Id, f.Tax.Id, PctOfGross(10m, f));
        Stage(f, f.Gift, Pct(10m, f.Rent));
        f.Budget.StagePercentage(second.Id, f.Rent.Id, Pct(10m, f.Gift)).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([harmless.Id, f.Proposal.Id, second.Id], May2027).Value;

        preview.Proposals.Select(p => p.IsBlocked).ShouldBe([false, false, true]);
        preview.Proposals[2].Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.IsLoop.ShouldBeTrue(),
            c => c.ProposalId.ShouldBe(f.Proposal.Id),
            c => c.ProposalName.ShouldBe("Giving"),
            c => c.LineName.ShouldBe("Rent"),
            c => c.Months.ShouldBe([5, 6, 7, 8, 9, 10, 11, 12]));
        AmountsOf(Previewed(preview, "Gift")).Skip(4).ShouldAllBe(a => a == 500m);
        f.Budget.Preview([second.Id], May2027).Value.Proposals.Single().IsBlocked.ShouldBeFalse();
    }

    [Test]
    public void AProposalThatLoopsWithThePlanAsItIsNowIsBlockedAndItsCommitChangesNothing()
    {
        Fixture f = NewFixture();
        Stage(f, f.Rent, Pct(10m, f.Gift));
        f.Budget.StageOverride(f.Proposal.Id, f.Rent.Id, 9, Rand(1), May2027);
        Stage(f, f.Gift, null);
        f.Budget.SetPercentage(f.Gift.Id, Pct(10m, f.Rent), May2027).IsSuccess.ShouldBeTrue();
        ProposalChange clear = f.Proposal.Changes.Single(c => c.LineId == f.Gift.Id);
        f.Budget.Preview([f.Proposal.Id], May2027).Value.Proposals.Single().IsBlocked.ShouldBeFalse();
        f.Budget.TakeOutProposalChange(f.Proposal.Id, clear.Id).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;
        BudgetError refused = f.Budget.CommitProposal(f.Proposal.Id, May2027).Error;

        preview.Proposals.Single().Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.IsLoop.ShouldBeTrue(),
            c => c.ProposalId.ShouldBeNull(),
            c => c.LineName.ShouldBe("Rent"));
        refused.ShouldBeOfType<PercentageCycleError>();
        f.Rent.Percentage.ShouldBeNull();
        f.Rent.Overrides.ShouldBeEmpty();
        f.Budget.Proposals.ShouldContain(f.Proposal);
    }

    // ---- commit

    [Test]
    public void CommittingWritesEachLineAfterWhatItFollowsAndRaisesItsEvent()
    {
        Fixture f = NewFixture();
        Stage(f, f.Tithe, Pct(20m, f.Gift));
        Stage(f, f.Gift, Pct(10m, f.Rent));
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rent.Id, 5, Rand(8_000));
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;
        f.Budget.ClearDomainEvents();

        IReadOnlyList<CommittedLine> committed = f.Budget.CommitProposal(f.Proposal.Id, May2027).Value;

        committed.Select(c => (c.LineId, c.Months[0].Amount.Amount)).ShouldBe([(f.Tithe.Id, 160m), (f.Gift.Id, 800m), (f.Rent.Id, 8_000m)]);
        f.Budget.DomainEvents.OfType<LinePercentageChangedEvent>().Select(e => e.LineId).ShouldBe([f.Tithe.Id, f.Gift.Id]);
        foreach (PreviewedLine line in preview.Lines)
        {
            StoredOf(f.Budget.Lines.Single(l => l.Name == line.Name)).ShouldBe(AmountsOf(line), line.Name);
        }
    }

    [Test]
    public void ClearingALineThatHasNoPercentageLeavesItAsItIs()
    {
        Fixture f = NewFixture();
        f.Budget.AddYearlyChange(f.Gift.Id, 8, 10m, null, May2027);
        Stage(f, f.Gift, null).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        ItShouldCommitWhatThePreviewShowed(f, preview);
        f.Gift.YearlyChanges.ShouldHaveSingleItem();
    }

    [Test]
    public void ACommitIsRefusedWhenTheLineBecameAnEventLineOrWasMadeAPercentageAfterAnAmountWasStaged()
    {
        Fixture f = NewFixture();
        Proposal typed = f.Budget.CreateProposal("Typed").Value;
        Stage(f, f.Gift, Pct(10m, f.Rent));
        f.Budget.StageDatedChange(typed.Id, f.Rent.Id, 6, Rand(1));
        f.Budget.EditLine(f.Gift.Id, new LineChanges(LineType: LineType.Event), Members, Tags).IsSuccess.ShouldBeTrue();
        f.Budget.SetPercentage(f.Rent.Id, PctOfGross(10m, f), May2027).IsSuccess.ShouldBeTrue();

        f.Budget.CommitProposal(f.Proposal.Id, May2027).Error.ShouldBeOfType<EventLineCannotFollowError>();
        f.Budget.CommitProposal(typed.Id, May2027).Error.ShouldBeOfType<LineIsCalculatedError>();
    }

    // ---- what a percentage follows goes

    [Test]
    public void APercentageGoesWithTheLineNewLineOrPayslipItFollows()
    {
        Fixture f = NewFixture();
        Payslip side = f.Budget.AddPayslip("Side job", Anna, Members).Value;
        ProposalChange gym = f.Budget.StageNewLine(
            f.Proposal.Id,
            new NewLine(f.Rent.CategoryId, "Gym", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
        Stage(f, f.Gift, Pct(10m, gym.NewLineId!.Value));
        Stage(f, f.Rent, Pct(10m, f.Service));
        Stage(f, f.Tax, Percentage.Create(10m, PercentageBase.OfPayslip(side.Id)).Value);

        f.Budget.TakeOutProposalChange(f.Proposal.Id, gym.Id).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.Select(c => c.LineId).ShouldBe([f.Rent.Id, f.Tax.Id]);
        f.Budget.RemoveLine(f.Service.Id, false, false).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.Select(c => c.LineId).ShouldBe([f.Tax.Id]);
        f.Budget.RemovePayslip(side.Id, false, false).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.ShouldBeEmpty();
    }

    // ---- year copy

    [Test]
    public void YearCopyFollowsNextYearsBaseAndLeavesOutAPercentageWhoseBaseIsNotCarried()
    {
        Fixture f = NewFixture();
        LineId gym = StageNew(f, "Gym");
        Stage(f, f.Gift, Pct(10m, gym));
        f.Budget.StagePercentage(f.Proposal.Id, gym, PctOfGross(5m, f));
        Stage(f, f.Rent, Pct(20m, f.Tax));
        Stage(f, f.Tithe, null);
        Stage(f, f.Tax, Pct(20m, f.Service));

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027, [new EventLineChoice(f.Service.Id, Keep: false)]).Value;

        IReadOnlyList<ProposalChange> carried = next.Proposals.ShouldHaveSingleItem().Changes;
        LineId Next(string name) => next.Lines.Single(l => l.Name == name).Id;
        LineId nextGym = carried[0].NewLineId!.Value;
        carried.Skip(1).Select(c => (c.LineId, c.Percentage)).ShouldBe(
        [
            (Next("Gift"), Pct(10m, nextGym)),
            (nextGym, Percentage.Create(5m, PercentageBase.OfPayslip(next.Payslips.Single().Id)).Value),
            (Next("Rent"), Pct(20m, Next("Tax"))),
            (Next("Tithe"), null)
        ]);
    }

    // ---- helpers

    // Commits the proposal the preview was made of, and compares every previewed line with what the plan then holds
    private static void ItShouldCommitWhatThePreviewShowed(Fixture f, PlanPreview preview)
    {
        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine previewed in preview.Lines)
        {
            StoredOf(f.Budget.Lines.Single(l => l.Name == previewed.Name)).ShouldBe(AmountsOf(previewed), previewed.Name);
        }
    }

    private static Result<ProposalChange, BudgetError> Stage(Fixture f, Line line, Percentage? percentage) =>
        f.Budget.StagePercentage(f.Proposal.Id, line.Id, percentage);

    private static PreviewedLine Previewed(PlanPreview preview, string name) => preview.Lines.Single(l => l.Name == name);

    private static decimal[] AmountsOf(PreviewedLine line) => [.. line.Months.Select(m => m.Amount.Amount)];

    private static decimal[] StoredOf(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static Percentage Pct(decimal rate, Line @base) => Pct(rate, @base.Id);

    private static Percentage Pct(decimal rate, LineId @base) => Percentage.Create(rate, PercentageBase.OfLine(@base)).Value;

    private static Percentage PctOfGross(decimal rate, Fixture f) => Percentage.Create(rate, PercentageBase.OfPayslip(f.Payslip.Id)).Value;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static LineId StageNew(Fixture f, string name, LineType type = LineType.Fixed) => f.Budget.StageNewLine(
        f.Proposal.Id,
        new NewLine(f.Rent.CategoryId, name, LineDirection.Expense, type, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        Tags).Value.NewLineId!.Value;

    // Salary earns R30 000 and Tax takes R4 000 all year; Rent plans R5 000 and Gift R300; Tithe is 10% of Rent from
    // May, and Service is an event line
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Payslip payslip = budget.AddPayslip("Main job", Anna, Members).Value;
        Line salary = AddPayslipLine("Salary", PayslipKind.Earning, LineDirection.Income);
        Line tax = AddPayslipLine("Tax", PayslipKind.Tax, LineDirection.Expense);
        Line rent = AddLine("Rent");
        Line gift = AddLine("Gift");
        Line tithe = AddLine("Tithe");
        Line service = AddLine("Service", LineType.Event);
        budget.Commit(
            1,
            [new LineAmount(salary.Id, Rand(30_000)), new LineAmount(tax.Id, Rand(4_000)), new LineAmount(rent.Id, Rand(5_000)), new LineAmount(gift.Id, Rand(300))],
            January2027).IsSuccess.ShouldBeTrue();
        budget.SetPercentage(tithe.Id, Pct(10m, rent), May2027).IsSuccess.ShouldBeTrue();

        return new Fixture(budget, payslip, tax, rent, gift, tithe, service, budget.CreateProposal("Giving").Value);

        Line AddLine(string name, LineType type = LineType.Fixed) => budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, type, [new Payer(Anna, 100)], Beneficiary.Household), Members, Tags).Value;

        Line AddPayslipLine(string name, PayslipKind kind, LineDirection direction) => budget.AddLine(
            new NewLine(
                budget.Lines.Single(l => l.Id == payslip.NetPayLineId).CategoryId, name, direction, LineType.Fixed, [],
                Beneficiary.ForMember(Anna), PayslipId: payslip.Id, PayslipKind: kind),
            Members,
            Tags).Value;
    }

    private sealed record Fixture(
        BudgetAggregate Budget,
        Payslip Payslip,
        Line Tax,
        Line Rent,
        Line Gift,
        Line Tithe,
        Line Service,
        Proposal Proposal)
    {
        public Line NetPay => Budget.Lines.Single(l => l.Id == Payslip.NetPayLineId);
    }
}
