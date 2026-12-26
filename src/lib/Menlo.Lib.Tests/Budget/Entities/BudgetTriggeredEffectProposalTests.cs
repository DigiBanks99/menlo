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
/// Who pays and rental shares that follow a trigger, staged into a proposal: staged, previewed as the same effect in the
/// plan would work out, blocked by a clash, removed, committed and carried by year copy, with the current month pinned to
/// May 2027.
/// </summary>
public sealed class BudgetTriggeredEffectProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly October2027 = new(2027, 10, 1);
    private static readonly DateOnly January2028 = new(2028, 1, 1);

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna, Ben };

    private static IReadOnlySet<RentalUnitId> Units { get; } = new HashSet<RentalUnitId> { Cottage, Flat };

    // ---- staging

    [Test]
    public void BothKindsAreStagedOnAPlanTriggerAndANewOneWithoutTouchingThePlan()
    {
        Fixture f = NewFixture();
        TriggerId job = NewTrigger(f, 6);

        ProposalChange payers = Pays(f, f.Rates.Id, f.School.Id, Ben).Value;
        ProposalChange share = Shares(f, f.Rates.Id, job, Cottage, 40m).Value;
        ProposalChange again = Pays(f, f.Rates.Id, f.School.Id, Anna).Value;

        payers.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.TriggeredPayers),
            c => c.LineId.ShouldBe(f.Rates.Id),
            c => c.TriggerId.ShouldBe(f.School.Id),
            c => c.Payers.ShouldBe([new Payer(Ben, 100)]),
            c => c.Aspect.ShouldBe(ProposalChangeAspect.Payers));
        share.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.TriggeredRentalShare),
            c => c.TriggerId.ShouldBe(job),
            c => c.RentalUnitId.ShouldBe(Cottage),
            c => c.Percent.ShouldBe(40m),
            c => c.Aspect.ShouldBe(ProposalChangeAspect.RentalShares));
        again.Id.ShouldNotBe(payers.Id);
        f.Proposal.Changes.Count.ShouldBe(4);
        f.Rates.TriggeredPayerChanges.ShouldBeEmpty();
        f.Rates.TriggeredRentalShares.ShouldBeEmpty();
    }

    [Test]
    public void AnEventLineAPercentageLineAndANewLineTakeWhoPays()
    {
        Fixture f = NewFixture();
        LineId added = NewLine(f, LineDirection.Expense);

        Pays(f, f.Service.Id, f.School.Id, Ben).IsSuccess.ShouldBeTrue();
        Pays(f, f.Tithe.Id, f.School.Id, Ben).IsSuccess.ShouldBeTrue();
        Pays(f, f.Salary.Id, f.School.Id, Ben).IsSuccess.ShouldBeTrue();
        Pays(f, added, f.School.Id, Ben).IsSuccess.ShouldBeTrue();
        Shares(f, added, f.School.Id, Cottage, 40m).IsSuccess.ShouldBeTrue();
        PreviewedLine line = Previewed(Preview(f), "New");

        line.Payers.Select(p => p.Payers.Single().UserId == Ben).ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= 8)]);
        line.Payers.Select(p => p.IsProposed).ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= 8)]);
        line.RentalShares.Select(s => s.Shares.SingleOrDefault()?.Percent ?? 0m).ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= 8 ? 40m : 0m)]);
        CommitGives(f, Preview(f));
    }

    [Test]
    public void WhoPaysIsRefusedForTheReasonsThePlansOwnIs()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Other").Value;
        TriggerId elsewhere = f.Budget.StageNewTrigger(other.Id, "Elsewhere", 6, May2027).Value.NewTriggerId!.Value;

        f.Budget.StageTriggeredPayers(ProposalId.NewId(), f.Rates.Id, f.School.Id, [new Payer(Ben, 100)], Members).Error.ShouldBeOfType<ProposalNotFoundError>();
        Pays(f, LineId.NewId(), f.School.Id, Ben).Error.ShouldBeOfType<LineNotFoundError>();
        Pays(f, f.Rates.Id, TriggerId.NewId(), Ben).Error.ShouldBeOfType<TriggerNotFoundError>();
        Pays(f, f.Rates.Id, elsewhere, Ben).Error.ShouldBeOfType<TriggerNotFoundError>();
        Pays(f, f.Rates.Id, f.School.Id, UserId.NewId()).Error.ShouldBeOfType<PayerNotAMemberError>();
        f.Budget.StageTriggeredPayers(f.Proposal.Id, f.Rates.Id, f.School.Id, [new Payer(Ben, 90)], Members).Error.ShouldBeOfType<InvalidPayersError>();
        f.Proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void ARentalShareIsRefusedForTheReasonsThePlansOwnIs()
    {
        Fixture f = NewFixture();
        LineId income = NewLine(f, LineDirection.Income);

        f.Budget.StageTriggeredRentalShare(ProposalId.NewId(), f.Rates.Id, f.School.Id, Cottage, 40m, May2027, Units).Error.ShouldBeOfType<ProposalNotFoundError>();
        Shares(f, LineId.NewId(), f.School.Id, Cottage, 40m).Error.ShouldBeOfType<LineNotFoundError>();
        Shares(f, f.Salary.Id, f.School.Id, Cottage, 40m).Error.ShouldBeOfType<RentalShareNotExpenseError>();
        Shares(f, income, f.School.Id, Cottage, 40m).Error.ShouldBeOfType<RentalShareNotExpenseError>();
        Shares(f, f.Rates.Id, TriggerId.NewId(), Cottage, 40m).Error.ShouldBeOfType<TriggerNotFoundError>();
        Shares(f, f.Rates.Id, f.School.Id, RentalUnitId.NewId(), 40m).Error.ShouldBeOfType<RentalUnitNotFoundError>();
        Shares(f, f.Rates.Id, f.School.Id, Cottage, -1m).Error.ShouldBeOfType<InvalidRentalShareError>();
        Shares(f, f.Rates.Id, f.School.Id, Cottage, 101m).Error.ShouldBeOfType<InvalidRentalShareError>();
        f.Proposal.Changes.Count.ShouldBe(1);
    }

    [Test]
    public void SharesCannotPassAHundredPercentWithTheProposalsOtherChangesCounted()
    {
        Fixture f = NewFixture();
        TriggerId job = NewTrigger(f, 11);
        f.Budget.SetRentalShare(f.Rates.Id, Flat, 5, 50m, May2027, Units).IsSuccess.ShouldBeTrue();
        Shares(f, f.Rates.Id, job, Cottage, 60m).Error.ShouldBeOfType<InvalidRentalShareError>();

        // Room is made from October, so a share that waits for November fits, until its trigger comes sooner
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 10, 40m, May2027, Units).IsSuccess.ShouldBeTrue();
        Shares(f, f.Rates.Id, job, Cottage, 60m).IsSuccess.ShouldBeTrue();
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 12, 45m, May2027, Units).Error.ShouldBeOfType<InvalidRentalShareError>();
        f.Budget.StageTriggerChange(f.Proposal.Id, job, "Job", 9, May2027).Error.ShouldBeOfType<InvalidRentalShareError>();
        ProposalChange trigger = f.Proposal.Changes.Single(c => c.NewTriggerId == job);
        (trigger.TriggerName, trigger.Month).ShouldBe(("New job", 11));
        f.Budget.StageTriggerChange(f.Proposal.Id, job, null, 10, May2027).IsSuccess.ShouldBeTrue();

        // The plan's own trigger holds staged shares to the same rule when it moves
        Fixture plan = NewFixture();
        plan.Budget.StageRentalShare(plan.Proposal.Id, plan.Rates.Id, Flat, 5, 50m, May2027, Units).IsSuccess.ShouldBeTrue();
        plan.Budget.StageRentalShare(plan.Proposal.Id, plan.Rates.Id, Flat, 8, 0m, May2027, Units).IsSuccess.ShouldBeTrue();
        Shares(plan, plan.Rates.Id, plan.School.Id, Cottage, 60m).IsSuccess.ShouldBeTrue();
        plan.Budget.StageTriggerChange(plan.Proposal.Id, plan.School.Id, null, 7, May2027).Error.ShouldBeOfType<InvalidRentalShareError>();
        plan.Budget.StageTriggerChange(plan.Proposal.Id, plan.School.Id, null, 9, May2027).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ATriggerAStagedEffectFollowsStaysInThePlanAndANewOneTakesItsEffectsWithIt()
    {
        Fixture f = NewFixture();
        ProposalChange payers = Pays(f, f.Rates.Id, f.School.Id, Ben).Value;
        TriggerId job = NewTrigger(f, 6);
        Shares(f, f.Rates.Id, job, Cottage, 40m);

        f.Budget.RemoveTrigger(f.School.Id).Error.ShouldBeOfType<TriggerHasEffectsError>();
        f.Budget.TakeOutProposalChange(f.Proposal.Id, f.Proposal.Changes.Single(c => c.NewTriggerId == job).Id).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.ShouldHaveSingleItem().ShouldBeSameAs(payers);
        f.Budget.TakeOutProposalChange(f.Proposal.Id, payers.Id).IsSuccess.ShouldBeTrue();
        f.Budget.RemoveTrigger(f.School.Id).IsSuccess.ShouldBeTrue();
    }

    // ---- preview and commit

    [Test]
    [Arguments(6)]
    [Arguments(8)]
    [Arguments(10)]
    public void ThePreviewIsThePlanWithTheSameEffectsAndTheCommitGivesThePreview(int dated)
    {
        Fixture staged = WithDated(dated);
        Fixture direct = WithDated(dated);
        Pays(staged, staged.Rates.Id, staged.School.Id, Ben).IsSuccess.ShouldBeTrue();
        Shares(staged, staged.Rates.Id, staged.School.Id, Cottage, 50m).IsSuccess.ShouldBeTrue();
        PaysInPlan(direct, Ben);
        SharesInPlan(direct, Cottage, 50m);

        PlanPreview preview = Preview(staged);

        PreviewIs(preview, staged, direct);
        Previewed(preview, "Rates").Payers.Select(p => p.IsProposed)
            .ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= 8 && (dated <= 8 || m < dated))]);
        preview.Lines.ShouldHaveSingleItem();
        Previewed(preview, "Rates").TriggeredPayerChanges.ShouldHaveSingleItem().Id.Value
            .ShouldBe(staged.Proposal.Changes[0].Id.Value);
        Previewed(preview, "Rates").TriggeredRentalShares.ShouldHaveSingleItem().Id.Value
            .ShouldBe(staged.Proposal.Changes[1].Id.Value);
        CommitGives(staged, preview);
    }

    [Test]
    public void TheEffectsMoveWithAMovedTriggerAndTheLaterStagedWins()
    {
        Fixture staged = NewFixture();
        Fixture direct = NewFixture();
        PaysInPlan(staged, Ben);
        SharesInPlan(staged, Cottage, 10m);
        Pays(staged, staged.Rates.Id, staged.School.Id, Ben);
        staged.Budget.StageTriggeredPayers(staged.Proposal.Id, staged.Rates.Id, staged.School.Id, [new Payer(Anna, 40), new Payer(Ben, 60)], Members);
        Shares(staged, staged.Rates.Id, staged.School.Id, Cottage, 20m);
        Shares(staged, staged.Rates.Id, staged.School.Id, Cottage, 30m);
        staged.Budget.StageTriggerChange(staged.Proposal.Id, staged.School.Id, null, 6, May2027).IsSuccess.ShouldBeTrue();
        direct.Budget.UpdateTrigger(direct.School.Id, null, 6, May2027).IsSuccess.ShouldBeTrue();
        direct.Budget.AddTriggeredPayers(direct.Rates.Id, direct.School.Id, [new Payer(Anna, 40), new Payer(Ben, 60)], May2027, Members);
        SharesInPlan(direct, Cottage, 30m);

        PlanPreview preview = Preview(staged);

        PreviewIs(preview, staged, direct);
        CommitGives(staged, preview);
    }

    [Test]
    public void ACommitFollowsANewTriggerAndRaisesWhatThePlanRaises()
    {
        Fixture f = NewFixture();
        TriggerId job = NewTrigger(f, 6);
        Pays(f, f.Rates.Id, job, Ben);
        Shares(f, f.Rates.Id, job, Cottage, 40m);
        PlanPreview preview = Preview(f);
        f.Budget.ClearDomainEvents();

        CommitGives(f, preview);

        TriggerId added = f.Budget.Triggers.Single(t => t.Name == "New job").Id;
        TriggeredPayerChange payers = f.Rates.TriggeredPayerChanges.ShouldHaveSingleItem();
        TriggeredRentalShare share = f.Rates.TriggeredRentalShares.ShouldHaveSingleItem();
        payers.TriggerId.ShouldBe(added);
        share.TriggerId.ShouldBe(added);
        f.Budget.DomainEvents.OfType<LineTriggeredPayersAddedEvent>().ShouldHaveSingleItem().ShouldBe(
            new LineTriggeredPayersAddedEvent(f.Budget.Id, f.Rates.Id, payers.Id, added));
        f.Budget.DomainEvents.OfType<LineTriggeredRentalShareAddedEvent>().ShouldHaveSingleItem().ShouldBe(
            new LineTriggeredRentalShareAddedEvent(f.Budget.Id, f.Rates.Id, share.Id, added));
    }

    [Test]
    public void AMonthThatIsOverKeepsWhoPaidAndItsShare()
    {
        Fixture staged = NewFixture();
        Fixture direct = NewFixture();
        Pays(staged, staged.Rates.Id, staged.School.Id, Ben);
        Shares(staged, staged.Rates.Id, staged.School.Id, Cottage, 50m);
        PaysInPlan(direct, Ben, October2027);
        SharesInPlan(direct, Cottage, 50m, October2027);

        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], October2027).Value;

        PreviewIs(preview, staged, direct);
        Previewed(preview, "Rates").Payers[8].Payers.Single().UserId.ShouldBe(Anna);
        Previewed(preview, "Rates").Payers[9].Payers.Single().UserId.ShouldBe(Ben);
        CommitGives(staged, preview, October2027);
    }

    [Test]
    public void ACommitIsRefusedWhenThePlansOwnSharesHaveTakenTheRoom()
    {
        Fixture f = NewFixture();
        Shares(f, f.Rates.Id, f.School.Id, Cottage, 60m).IsSuccess.ShouldBeTrue();
        f.Budget.SetRentalShare(f.Rates.Id, Flat, 9, 50m, May2027, Units).IsSuccess.ShouldBeTrue();

        f.Budget.CommitProposal(f.Proposal.Id, May2027).Error.ShouldBeOfType<InvalidRentalShareError>();

        f.Rates.TriggeredRentalShares.ShouldBeEmpty();
    }

    // ---- conflicts

    [Test]
    public void TheEffectsClashByWhatTheyAreAboutFromTheTriggersMonth()
    {
        Fixture f = NewFixture();
        Pays(f, f.Rates.Id, f.School.Id, Ben);
        Shares(f, f.Rates.Id, f.School.Id, Cottage, 40m);
        Proposal amounts = f.Budget.CreateProposal("Amounts").Value;
        f.Budget.StageDatedChange(amounts.Id, f.Rates.Id, 5, Rand(1));
        Proposal payers = f.Budget.CreateProposal("Payers").Value;
        f.Budget.StagePayersChange(payers.Id, f.Rates.Id, 5, [new Payer(Anna, 100)], Members);
        Proposal shares = f.Budget.CreateProposal("Shares").Value;
        f.Budget.StageRentalShare(shares.Id, f.Rates.Id, Flat, 11, 10m, May2027, Units);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, amounts.Id, payers.Id, shares.Id], May2027).Value;

        preview.Proposals.Select(p => p.IsBlocked).ShouldBe([false, false, true, true]);
        preview.Proposals[2].Conflict!.Months.ShouldBe([8, 9, 10, 11, 12]);
        preview.Proposals[3].Conflict!.Months.ShouldBe([11, 12]);
    }

    [Test]
    public void AMoveInAnotherProposalWorksWithTheEffectsUntilTheyReachAClash()
    {
        Fixture f = NewFixture();
        Pays(f, f.Rates.Id, f.School.Id, Ben);
        Proposal move = f.Budget.CreateProposal("Move").Value;
        f.Budget.StageTriggerChange(move.Id, f.School.Id, null, 6, May2027);
        Proposal share = f.Budget.CreateProposal("Share").Value;
        f.Budget.StageRentalShare(share.Id, f.Rates.Id, Flat, 5, 10m, May2027, Units);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, share.Id, move.Id], May2027).Value;

        preview.Proposals.ShouldAllBe(p => !p.IsBlocked);
        Previewed(preview, "Rates").Payers.Select(p => p.Payers.Single().UserId == Ben)
            .ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= 6)]);
    }

    // ---- removals

    [Test]
    [Arguments(ProposalChangeKind.TriggeredPayers)]
    [Arguments(ProposalChangeKind.TriggeredRentalShare)]
    public void ARemovalPreviewsAndCommitsAsRemovingItFromThePlan(ProposalChangeKind kind)
    {
        Fixture staged = NewFixture();
        Fixture direct = NewFixture();
        PaysInPlan(staged, Ben);
        SharesInPlan(staged, Cottage, 40m);
        if (kind == ProposalChangeKind.TriggeredPayers)
        {
            SharesInPlan(direct, Cottage, 40m);
        }
        else
        {
            PaysInPlan(direct, Ben);
        }

        ProposalChange removal = staged.Budget.StageRemoval(staged.Proposal.Id, staged.Rates.Id, EffectOf(staged.Rates, kind), May2027).Value;
        PlanPreview preview = Preview(staged);

        removal.Aspect.ShouldBe(kind == ProposalChangeKind.TriggeredPayers ? ProposalChangeAspect.Payers : ProposalChangeAspect.RentalShares);
        PreviewIs(preview, staged, direct);
        Previewed(preview, "Rates").TriggeredPayerChanges.Count.ShouldBe(direct.Rates.TriggeredPayerChanges.Count);
        Previewed(preview, "Rates").TriggeredRentalShares.Count.ShouldBe(direct.Rates.TriggeredRentalShares.Count);
        CommitGives(staged, preview);
        staged.Rates.Has(removal.Removes!).ShouldBeFalse();
    }

    [Test]
    [Arguments(ProposalChangeKind.TriggeredPayers)]
    [Arguments(ProposalChangeKind.TriggeredRentalShare)]
    public void ARemovalIsRefusedForAnEffectTheLineDoesNotHaveAndGoesWhenThePlanLosesTheEffect(ProposalChangeKind kind)
    {
        Fixture f = NewFixture();
        PaysInPlan(f, Ben);
        SharesInPlan(f, Cottage, 40m);
        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, RemovedChange.WithId(kind, Guid.NewGuid()), May2027).Error.ShouldBeOfType<TriggerEffectNotFoundError>();
        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, RemovedChange.InMonth(kind, 8), May2027).Error.ShouldBeOfType<InvalidProposalChangeError>();
        RemovedChange effect = EffectOf(f.Rates, kind);
        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, effect, May2027).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.Count.ShouldBe(1);

        (kind == ProposalChangeKind.TriggeredPayers
            ? f.Budget.RemoveTriggeredPayers(f.Rates.Id, new TriggeredPayerChangeId(effect.Id!.Value), May2027)
            : f.Budget.RemoveTriggeredRentalShare(f.Rates.Id, new TriggeredRentalShareId(effect.Id!.Value), May2027)).IsSuccess.ShouldBeTrue();

        f.Proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void ARemovalMakesRoomForAnotherUnitsShare()
    {
        Fixture f = NewFixture();
        SharesInPlan(f, Cottage, 80m);
        Shares(f, f.Rates.Id, f.School.Id, Flat, 50m).Error.ShouldBeOfType<InvalidRentalShareError>();

        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, EffectOf(f.Rates, ProposalChangeKind.TriggeredRentalShare), May2027).IsSuccess.ShouldBeTrue();

        Shares(f, f.Rates.Id, f.School.Id, Flat, 50m).IsSuccess.ShouldBeTrue();
        CommitGives(f, Preview(f));
        f.Rates.TriggeredRentalShares.ShouldHaveSingleItem().RentalUnitId.ShouldBe(Flat);
    }

    // ---- year copy

    [Test]
    public void YearCopyCarriesTheEffectsAndTheirRemovalsWhileTheTriggerIsExpected()
    {
        Fixture f = NewFixture();
        PaysInPlan(f, Anna);
        PaysInPlan(f, Ben);
        SharesInPlan(f, Cottage, 10m);
        TriggerId job = NewTrigger(f, 6);
        Pays(f, f.Rates.Id, f.School.Id, Ben);
        Shares(f, f.Rates.Id, job, Flat, 40m);
        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, RemovedChange.WithId(ProposalChangeKind.TriggeredPayers, f.Rates.TriggeredPayerChanges.Last().Id.Value), May2027);
        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, EffectOf(f.Rates, ProposalChangeKind.TriggeredRentalShare), May2027);

        BudgetAggregate next = f.Budget.CopyToNextYear([new TriggerChoice(f.School.Id, Realized: false)], October2027).Value;

        Line rates = next.Lines.Single(l => l.Name == "Rates");
        IReadOnlyList<ProposalChange> carried = next.Proposals.ShouldHaveSingleItem().Changes;
        carried.Select(c => c.Kind).ShouldBe(
        [
            ProposalChangeKind.NewTrigger,
            ProposalChangeKind.TriggeredPayers,
            ProposalChangeKind.TriggeredRentalShare,
            ProposalChangeKind.Removal,
            ProposalChangeKind.Removal
        ]);
        carried[1].ShouldSatisfyAllConditions(
            c => c.LineId.ShouldBe(rates.Id),
            c => c.TriggerId.ShouldBe(next.Triggers.Single().Id),
            c => c.Payers.ShouldBe([new Payer(Ben, 100)]));
        carried[2].ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(carried[0].NewTriggerId),
            c => c.RentalUnitId.ShouldBe(Flat),
            c => c.Percent.ShouldBe(40m));
        carried[3].Removes!.Id.ShouldBe(rates.TriggeredPayerChanges.Last().Id.Value);
        carried[4].Removes!.Id.ShouldBe(rates.TriggeredRentalShares.Single().Id.Value);
        next.CommitProposal(next.Proposals.Single().Id, January2028).IsSuccess.ShouldBeTrue();
        rates.TriggeredPayerChanges.Select(c => c.Payers.Single().UserId).ShouldBe([Anna, Ben]);
    }

    [Test]
    public void YearCopyLeavesTheEffectsOutWhenTheTriggerHasHappenedAndPuttingItBackPutsThemBack()
    {
        Fixture f = NewFixture();
        PaysInPlan(f, Ben);
        f.Budget.StagePayersChange(f.Proposal.Id, f.Water.Id, 6, [new Payer(Ben, 100)], Members);
        f.Budget.StageTriggeredPayers(f.Proposal.Id, f.Rates.Id, f.School.Id, [new Payer(Anna, 40), new Payer(Ben, 60)], Members);
        Shares(f, f.Rates.Id, f.School.Id, Cottage, 40m);
        f.Budget.StageRemoval(f.Proposal.Id, f.Rates.Id, EffectOf(f.Rates, ProposalChangeKind.TriggeredPayers), May2027);

        BudgetAggregate next = f.Budget.CopyToNextYear([new TriggerChoice(f.School.Id, Realized: true)], October2027).Value;

        Proposal carried = next.Proposals.ShouldHaveSingleItem();
        carried.Changes.ShouldHaveSingleItem().Kind.ShouldBe(ProposalChangeKind.PayersChange);
        next.FoldedProposalChanges.Select(c => (c.Kind, c.Percent, c.RentalUnitId, c.Payers.Count)).ShouldBe(
        [
            (ProposalChangeKind.TriggeredPayers, null, null, 2),
            (ProposalChangeKind.TriggeredRentalShare, 40m, Cottage, 0)
        ]);

        Trigger back = next.UnfoldTrigger(next.FoldedTriggers.Single().Id, January2028).Value;

        next.FoldedProposalChanges.ShouldBeEmpty();
        carried.Changes.Select(c => (c.Kind, c.TriggerId, c.Percent, c.RentalUnitId, c.Payers.Count)).ShouldBe(
        [
            (ProposalChangeKind.PayersChange, null, null, null, 1),
            (ProposalChangeKind.TriggeredPayers, back.Id, null, null, 2),
            (ProposalChangeKind.TriggeredRentalShare, back.Id, 40m, Cottage, 0)
        ]);
    }

    // ---- helpers

    private static Result<ProposalChange, BudgetError> Pays(Fixture f, LineId line, TriggerId trigger, UserId payer) =>
        f.Budget.StageTriggeredPayers(f.Proposal.Id, line, trigger, [new Payer(payer, 100)], Members);

    private static Result<ProposalChange, BudgetError> Shares(Fixture f, LineId line, TriggerId trigger, RentalUnitId unit, decimal percent) =>
        f.Budget.StageTriggeredRentalShare(f.Proposal.Id, line, trigger, unit, percent, May2027, Units);

    private static void PaysInPlan(Fixture f, UserId payer, DateOnly? currentMonth = null) =>
        f.Budget.AddTriggeredPayers(f.Rates.Id, f.School.Id, [new Payer(payer, 100)], currentMonth ?? May2027, Members).IsSuccess.ShouldBeTrue();

    private static void SharesInPlan(Fixture f, RentalUnitId unit, decimal percent, DateOnly? currentMonth = null) =>
        f.Budget.AddTriggeredRentalShare(f.Rates.Id, f.School.Id, unit, percent, currentMonth ?? May2027, Units).IsSuccess.ShouldBeTrue();

    private static TriggerId NewTrigger(Fixture f, int month) =>
        f.Budget.StageNewTrigger(f.Proposal.Id, "New job", month, May2027).Value.NewTriggerId!.Value;

    private static RemovedChange EffectOf(Line line, ProposalChangeKind kind) => RemovedChange.WithId(
        kind,
        kind == ProposalChangeKind.TriggeredPayers ? line.TriggeredPayerChanges.Single().Id.Value : line.TriggeredRentalShares.Single().Id.Value);

    private static PlanPreview Preview(Fixture f) => f.Budget.Preview([f.Proposal.Id], May2027).Value;

    private static PreviewedLine Previewed(PlanPreview preview, string name) => preview.Lines.Single(l => l.Name == name);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    // Rates pays and shares, in every month, what the plan of the other budget does. A preview without shares leaves the
    // stored ones
    private static void PreviewIs(PlanPreview preview, Fixture staged, Fixture direct)
    {
        PreviewedLine rates = Previewed(preview, "Rates");
        for (int month = 1; month <= 12; month++)
        {
            rates.Payers[month - 1].Payers.ShouldBe(direct.Rates.PayersFor(month, direct.Budget.TriggerMonths), ignoreOrder: true, $"month {month}");
            (rates.RentalShares.Count == 0
                    ? staged.Rates.RentalShareFor(Cottage, month, staged.Budget.TriggerMonths)
                    : rates.RentalShares[month - 1].Shares.SingleOrDefault(s => s.RentalUnitId == Cottage)?.Percent ?? 0m)
                .ShouldBe(direct.Rates.RentalShareFor(Cottage, month, direct.Budget.TriggerMonths), $"month {month}");
        }
    }

    private static void CommitGives(Fixture f, PlanPreview preview, DateOnly? currentMonth = null)
    {
        f.Budget.CommitProposal(f.Proposal.Id, currentMonth ?? May2027).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine previewed in preview.Lines)
        {
            Line line = f.Budget.Lines.Single(l => l.Name == previewed.Name);
            foreach (ProposedPayers payers in previewed.Payers)
            {
                line.PayersFor(payers.Month, f.Budget.TriggerMonths).ShouldBe(payers.Payers, ignoreOrder: true, $"{previewed.Name} {payers.Month}");
            }

            foreach (ProposedRentalShares shares in previewed.RentalShares)
            {
                foreach (RentalUnitId unit in Units)
                {
                    line.RentalShareFor(unit, shares.Month, f.Budget.TriggerMonths)
                        .ShouldBe(shares.Shares.SingleOrDefault(s => s.RentalUnitId == unit)?.Percent ?? 0m, $"{previewed.Name} {shares.Month}");
                }
            }
        }
    }

    // Anna and Ben split Rates, and the cottage carries a tenth, from a month
    private static Fixture WithDated(int month)
    {
        Fixture f = NewFixture();
        f.Budget.SetPayers(f.Rates.Id, month, [new Payer(Anna, 50), new Payer(Ben, 50)], May2027, Members).IsSuccess.ShouldBeTrue();
        f.Budget.SetRentalShare(f.Rates.Id, Cottage, month, 10m, May2027, Units).IsSuccess.ShouldBeTrue();
        return f;
    }

    private static LineId NewLine(Fixture f, LineDirection direction) => f.Budget.StageNewLine(
        f.Proposal.Id,
        new NewLine(f.Rates.CategoryId, "New", direction, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        new HashSet<BeneficiaryTagId>()).Value.NewLineId!.Value;

    // Anna pays for everything all year. Rates plans R1 000 and Water R300, Tithe is 10% of Rates, Service is an event
    // line and Salary an income. School is expected in August, and the proposal, School plan, is empty
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = AddLine("Rates");
        Line water = AddLine("Water");
        Line tithe = AddLine("Tithe");
        Line service = AddLine("Service", type: LineType.Event);
        Line salary = AddLine("Salary", LineDirection.Income);
        budget.Commit(1, [new LineAmount(rates.Id, Rand(1_000)), new LineAmount(water.Id, Rand(300))], January2027).IsSuccess.ShouldBeTrue();
        budget.SetPercentage(tithe.Id, Percentage.Create(10m, PercentageBase.OfLine(rates.Id)).Value, January2027).IsSuccess.ShouldBeTrue();
        Trigger school = budget.AddTrigger("School", 8, May2027).Value;

        return new Fixture(budget, rates, water, tithe, service, salary, school, budget.CreateProposal("School plan").Value);

        Line AddLine(string name, LineDirection direction = LineDirection.Expense, LineType type = LineType.Fixed) => budget.AddLine(
            new NewLine(home.Id, name, direction, type, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
    }

    private sealed record Fixture(
        BudgetAggregate Budget,
        Line Rates,
        Line Water,
        Line Tithe,
        Line Service,
        Line Salary,
        Trigger School,
        Proposal Proposal);
}
