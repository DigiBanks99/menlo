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
/// Triggers staged into a proposal, new ones and moved or renamed ones: staged, previewed as moving them in the plan
/// would work out, blocked by a clash, committed and carried by year copy, with the current month pinned to May 2027.
/// </summary>
public sealed class BudgetTriggerProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly October2027 = new(2027, 10, 1);

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna, Ben };

    private static IReadOnlySet<RentalUnitId> Units { get; } = new HashSet<RentalUnitId> { Cottage, Flat };

    // ---- staging

    [Test]
    public void ANewTriggerIsStagedAndCanBeRenamedAndMovedWithoutTouchingThePlan()
    {
        Fixture f = NewFixture();

        ProposalChange staged = f.Budget.StageNewTrigger(f.Proposal.Id, "  New job ", 6, May2027).Value;
        TriggerId newJob = staged.NewTriggerId!.Value;
        ProposalChange moved = f.Budget.StageTriggerChange(f.Proposal.Id, newJob, null, 7, May2027).Value;
        f.Budget.StageTriggerChange(f.Proposal.Id, newJob, "Better job", null, May2027).IsSuccess.ShouldBeTrue();

        moved.ShouldBeSameAs(staged);
        f.Proposal.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.NewTrigger),
            c => c.TriggerName.ShouldBe("Better job"),
            c => c.Month.ShouldBe(7),
            c => c.Target.ShouldBeNull());
        f.Budget.Triggers.ShouldHaveSingleItem().Name.ShouldBe("School");
    }

    [Test]
    public void ATriggerChangeIsStagedOnceForEachTriggerAndStagingAgainReplacesIt()
    {
        Fixture f = NewFixture();

        ProposalChange first = Move(f, 10).Value;
        ProposalChange again = f.Budget.StageTriggerChange(f.Proposal.Id, f.School.Id, " Big school ", null, May2027).Value;

        again.Id.ShouldBe(first.Id);
        f.Proposal.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.TriggerChange),
            c => c.TriggerId.ShouldBe(f.School.Id),
            c => c.TriggerName.ShouldBe("Big school"),
            c => c.Month.ShouldBeNull());
        f.School.Name.ShouldBe("School");
        f.School.ExpectedMonth.ShouldBe(8);
    }

    [Test]
    public void TriggersAreRefusedForTheReasonsThePlansOwnAre()
    {
        Fixture f = NewFixture();

        f.Budget.StageNewTrigger(ProposalId.NewId(), "Job", 6, May2027).Error.ShouldBeOfType<ProposalNotFoundError>();
        f.Budget.StageNewTrigger(f.Proposal.Id, " ", 6, May2027).Error.ShouldBeOfType<InvalidTriggerNameError>();
        f.Budget.StageNewTrigger(f.Proposal.Id, new string('x', 91), 6, May2027).Error.ShouldBeOfType<InvalidTriggerNameError>();
        f.Budget.StageNewTrigger(f.Proposal.Id, "Job", 13, May2027).Error.ShouldBeOfType<InvalidMonthError>();
        f.Budget.StageNewTrigger(f.Proposal.Id, "Job", 4, May2027).Error.ShouldBeOfType<TriggerMonthFrozenError>();

        f.Budget.StageTriggerChange(ProposalId.NewId(), f.School.Id, null, 6, May2027).Error.ShouldBeOfType<ProposalNotFoundError>();
        f.Budget.StageTriggerChange(f.Proposal.Id, TriggerId.NewId(), null, 6, May2027).Error.ShouldBeOfType<TriggerNotFoundError>();
        f.Budget.StageTriggerChange(f.Proposal.Id, f.School.Id, null, null, May2027).Error.ShouldBeOfType<InvalidProposalChangeError>();
        f.Budget.StageTriggerChange(f.Proposal.Id, f.School.Id, "", null, May2027).Error.ShouldBeOfType<InvalidTriggerNameError>();
        Move(f, 0).Error.ShouldBeOfType<InvalidMonthError>();
        Move(f, 4).Error.ShouldBeOfType<TriggerMonthFrozenError>();
        f.Proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void ARentalSharesHundredPercentRuleMovesWithTheTrigger()
    {
        Fixture f = NewFixture();
        f.Budget.AddTriggeredRentalShare(f.Rates.Id, f.School.Id, Cottage, 60m, May2027, Units).IsSuccess.ShouldBeTrue();
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 5, 50m, May2027, Units).Error.ShouldBeOfType<InvalidRentalShareError>();
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 5, 40m, May2027, Units).IsSuccess.ShouldBeTrue();
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Cottage, 10, 0m, May2027, Units).IsSuccess.ShouldBeTrue();

        // The cottage's share ends in October, so the flat can carry half from then, until the trigger moves past it
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 10, 50m, May2027, Units).IsSuccess.ShouldBeTrue();
        BudgetError refused = Move(f, 11).Error;

        refused.ShouldBeOfType<InvalidRentalShareError>();
        Move(f, 9).IsSuccess.ShouldBeTrue();
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 9, 45m, May2027, Units).Error.ShouldBeOfType<InvalidRentalShareError>();
        f.Budget.StageRentalShare(f.Proposal.Id, f.Rates.Id, Flat, 8, 45m, May2027, Units).Error.ShouldBeOfType<InvalidRentalShareError>();
    }

    [Test]
    public void ATriggerAProposalNamesCannotBeRemovedFromThePlan()
    {
        Fixture f = NewFixture();
        TriggerId job = f.Budget.AddTrigger("Job", 9, May2027).Value.Id;
        ProposalChange change = f.Budget.StageTriggerChange(f.Proposal.Id, job, "Better job", null, May2027).Value;

        f.Budget.RemoveTrigger(job).Error.ShouldBeOfType<TriggerHasEffectsError>();
        f.Budget.TakeOutProposalChange(f.Proposal.Id, change.Id).IsSuccess.ShouldBeTrue();
        f.Budget.RemoveTrigger(job).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void TheRefusalNamesTheLinesAndProposalsThatUseTheTrigger()
    {
        Fixture f = NewFixture();
        TriggerId job = f.Budget.AddTrigger("New job", 9, May2027).Value.Id;
        f.Budget.StageTriggerChange(f.Proposal.Id, job, null, 10, May2027).IsSuccess.ShouldBeTrue();
        string moved = Refusal();

        Proposal cut = f.Budget.CreateProposal("Cut back").Value;
        f.Budget.StageTriggerChange(cut.Id, job, "Better job", null, May2027).IsSuccess.ShouldBeTrue();
        string both = Refusal();

        f.Budget.AddConditionalChange(f.Water.Id, job, 10m, null, May2027).IsSuccess.ShouldBeTrue();
        f.Budget.AddTriggeredPayers(f.Rates.Id, job, [new Payer(Ben, 100)], May2027, Members).IsSuccess.ShouldBeTrue();
        string linesToo = Refusal();

        f.Budget.AddTriggeredPayers(f.Tithe.Id, job, [new Payer(Ben, 100)], May2027, Members).IsSuccess.ShouldBeTrue();
        string threeLines = Refusal();

        moved.ShouldBe("New job can't be removed yet: the proposal Move uses it. Remove those first.");
        both.ShouldBe("New job can't be removed yet: the proposals Cut back and Move use it. Remove those first.");
        linesToo.ShouldBe(
            "New job can't be removed yet: changes on Rates and Water follow it, and the proposals Cut back and Move use it. Remove those first.");
        threeLines.ShouldStartWith("New job can't be removed yet: changes on Rates, Tithe and Water follow it, and");

        string Refusal() => f.Budget.RemoveTrigger(job).Error.ShouldBeOfType<TriggerHasEffectsError>().Message;
    }

    [Test]
    public void TheRefusalNamesAProposalWithAStagedChangeThatFollowsTheTrigger()
    {
        Fixture f = NewFixture();
        f.Budget.StageTriggeredPayers(f.Proposal.Id, f.Water.Id, f.School.Id, [new Payer(Ben, 100)], Members).IsSuccess.ShouldBeTrue();

        TriggerHasEffectsError refused = f.Budget.RemoveTrigger(f.School.Id).Error.ShouldBeOfType<TriggerHasEffectsError>();

        refused.LineNames.ShouldBeEmpty();
        refused.ProposalNames.ShouldBe(["Move"]);
    }

    // ---- preview

    [Test]
    [Arguments(11)]
    [Arguments(6)]
    [Arguments(5)]
    public void MovingATriggerPreviewsWhatMovingItInThePlanGives(int month)
    {
        Fixture staged = WithEffects();
        Fixture direct = WithEffects();
        Move(staged, month).IsSuccess.ShouldBeTrue();
        direct.Budget.UpdateTrigger(direct.School.Id, null, month, May2027).IsSuccess.ShouldBeTrue();

        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], May2027).Value;

        // Tithe follows Rates, so it moves too, and Water follows nothing
        preview.Lines.Select(l => l.Name).ShouldBe(["Rates", "Tithe"]);
        PreviewedLine rates = Previewed(preview, "Rates");
        AmountsOf(rates).ShouldBe(StoredOf(direct.Rates));
        AmountsOf(Previewed(preview, "Tithe")).ShouldBe(StoredOf(direct.Tithe));
        for (int m = 1; m <= 12; m++)
        {
            rates.Payers[m - 1].Payers.ShouldBe(direct.Rates.PayersFor(m, direct.Budget.TriggerMonths), ignoreOrder: true);
            rates.Payers[m - 1].IsProposed.ShouldBe(m >= Math.Min(8, month) && m < Math.Max(8, month), $"month {m}");
            (rates.RentalShares[m - 1].Shares.SingleOrDefault()?.Percent ?? 0m)
                .ShouldBe(direct.Rates.RentalShareFor(Cottage, m, direct.Budget.TriggerMonths));
            rates.Months[m - 1].Layers.Contains(PlanLayer.ConditionalChange).ShouldBe(m >= month);
        }

        preview.Triggers.ShouldHaveSingleItem().ShouldBe(
            new PreviewedTrigger(staged.School.Id, null, "School", month, TriggerState.Expected, "School", 8));
        staged.School.ExpectedMonth.ShouldBe(8);
        ItShouldCommitWhatThePreviewShowed(staged, preview);
    }

    [Test]
    public void TheViewsReadTheMovedTrigger()
    {
        Fixture staged = WithEffects();
        Fixture direct = WithEffects();
        Move(staged, 11).IsSuccess.ShouldBeTrue();
        direct.Budget.UpdateTrigger(direct.School.Id, null, 11, May2027).IsSuccess.ShouldBeTrue();
        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], May2027).Value;

        BudgetView previewedView = BudgetView.Personal(staged.Budget, Ben, MemberActuals.None, preview);
        BudgetView movedView = BudgetView.Personal(direct.Budget, Ben, MemberActuals.None);
        RentalView previewedUnit = RentalView.Of(2027, Cottage, staged.Budget.Lines, Actuals.None, May2027, staged.Budget.TriggerMonths, preview);
        RentalView movedUnit = RentalView.Of(2027, Cottage, direct.Budget.Lines, Actuals.None, May2027, direct.Budget.TriggerMonths);

        previewedView.Lines.Single(l => l.Name == "Rates").Planned.ShouldBe(movedView.Lines.Single(l => l.Name == "Rates").Planned);
        previewedUnit.Lines.Single().Planned.ShouldBe(movedUnit.Lines.Single().Planned);
        previewedUnit.Lines.Single().StoredPlanned.ShouldNotBeNull();
    }

    [Test]
    public void AMonthThatIsOverNeverChangesWhereverItsTriggerGoes()
    {
        Fixture staged = WithEffects();
        Fixture direct = WithEffects();

        // The trigger's month passed, so August and September are over
        staged.Budget.StageTriggerChange(staged.Proposal.Id, staged.School.Id, null, 12, October2027).IsSuccess.ShouldBeTrue();
        direct.Budget.UpdateTrigger(direct.School.Id, null, 12, October2027).IsSuccess.ShouldBeTrue();

        PlanPreview preview = staged.Budget.Preview([staged.Proposal.Id], October2027).Value;

        PreviewedLine rates = Previewed(preview, "Rates");
        AmountsOf(rates).ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1200m, 1200m, 1000m, 1000m, 1200m]);
        AmountsOf(rates).ShouldBe(StoredOf(direct.Rates));
        rates.Payers.Select(p => p.Payers.Single().UserId == Ben)
            .ShouldBe([false, false, false, false, false, false, false, true, true, false, false, true]);
        rates.Payers.Select(p => p.IsProposed)
            .ShouldBe([false, false, false, false, false, false, false, false, false, true, true, false]);
        rates.RentalShares.Select(s => s.Shares.Count).ShouldBe([0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 1]);
        rates.Months[8].Layers.ShouldContain(PlanLayer.ConditionalChange);
        staged.Budget.CommitProposal(staged.Proposal.Id, October2027).IsSuccess.ShouldBeTrue();
        StoredOf(staged.Rates).ShouldBe(AmountsOf(rates));
        staged.Rates.PayersFor(8, staged.Budget.TriggerMonths).Single().UserId.ShouldBe(Ben);
    }

    [Test]
    public void AChangeThatFollowsANewTriggerPreviewsFromItsMonthAndGoesWithIt()
    {
        Fixture f = NewFixture();
        ProposalChange job = f.Budget.StageNewTrigger(f.Proposal.Id, "New job", 6, May2027).Value;
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, job.NewTriggerId!.Value, 10m, null).IsSuccess.ShouldBeTrue();
        Proposal other = f.Budget.CreateProposal("Other").Value;

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;

        AmountsOf(Previewed(preview, "Water")).Skip(4).ShouldBe([300m, 330m, 330m, 330m, 330m, 330m, 330m, 330m]);
        preview.Triggers.Select(t => (t.Name, t.ExpectedMonth, t.ProposalId, t.StoredMonth))
            .ShouldBe([("School", 8, null, 8), ("New job", 6, f.Proposal.Id, null)]);
        f.Budget.StageConditionalChange(other.Id, f.Water.Id, job.NewTriggerId.Value, 10m, null).Error.ShouldBeOfType<TriggerNotFoundError>();

        f.Budget.TakeOutProposalChange(f.Proposal.Id, job.Id).IsSuccess.ShouldBeTrue();
        f.Proposal.Changes.ShouldBeEmpty();
    }

    [Test]
    public void DismissingAProposalLeavesNoTriggerBehind()
    {
        Fixture f = NewFixture();
        f.Budget.StageNewTrigger(f.Proposal.Id, "New job", 6, May2027);
        Move(f, 11);

        f.Budget.DismissProposal(f.Proposal.Id).IsSuccess.ShouldBeTrue();

        f.Budget.Triggers.ShouldHaveSingleItem().ExpectedMonth.ShouldBe(8);
    }

    // ---- conflicts

    [Test]
    [Arguments(9, true)]
    [Arguments(10, true)]
    [Arguments(7, false)]
    [Arguments(11, false)]
    public void AMoveClashesWithAnAmountOnlyInTheMonthsBetween(int overridden, bool blocked)
    {
        Fixture f = WithEffects();
        Proposal amount = f.Budget.CreateProposal("Amount").Value;
        f.Budget.StageOverride(amount.Id, f.Rates.Id, overridden, Rand(1), May2027);
        Move(f, 11);

        PreviewedProposal moveSecond = f.Budget.Preview([amount.Id, f.Proposal.Id], May2027).Value.Proposals[1];
        PreviewedProposal moveFirst = f.Budget.Preview([f.Proposal.Id, amount.Id], May2027).Value.Proposals[1];

        moveSecond.IsBlocked.ShouldBe(blocked);
        moveFirst.IsBlocked.ShouldBe(blocked);
        if (blocked)
        {
            moveSecond.Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
                c => c.LineName.ShouldBe("Rates"),
                c => c.TriggerId.ShouldBeNull(),
                c => c.Months.ShouldBe([overridden]));
        }
    }

    [Test]
    public void AMoveClashesByWhatEachOfTheTriggersEffectsIsAbout()
    {
        Fixture f = NewFixture();
        f.Budget.AddTriggeredPayers(f.Rates.Id, f.School.Id, [new Payer(Ben, 100)], May2027, Members).IsSuccess.ShouldBeTrue();
        f.Budget.AddTriggeredRentalShare(f.Water.Id, f.School.Id, Cottage, 50m, May2027, Units).IsSuccess.ShouldBeTrue();
        Move(f, 11);
        Proposal amounts = f.Budget.CreateProposal("Amounts").Value;
        f.Budget.StageDatedChange(amounts.Id, f.Rates.Id, 5, Rand(1));
        f.Budget.StageDatedChange(amounts.Id, f.Water.Id, 5, Rand(1));
        Proposal payers = f.Budget.CreateProposal("Payers").Value;
        f.Budget.StagePayersChange(payers.Id, f.Rates.Id, 9, [new Payer(Anna, 100)], Members);
        Proposal share = f.Budget.CreateProposal("Share").Value;
        f.Budget.StageRentalShare(share.Id, f.Water.Id, Flat, 10, 10m, May2027, Units);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, amounts.Id, payers.Id, share.Id], May2027).Value;

        preview.Proposals.Select(p => p.IsBlocked).ShouldBe([false, false, true, true]);
        preview.Proposals[2].Conflict!.Months.ShouldBe([9, 10]);
        preview.Proposals[3].Conflict!.LineName.ShouldBe("Water");
    }

    [Test]
    public void TwoChangesToOneTriggerAlwaysClashAndNameTheTrigger()
    {
        Fixture f = NewFixture();
        Move(f, 11);
        Proposal rename = f.Budget.CreateProposal("Rename").Value;
        f.Budget.StageTriggerChange(rename.Id, f.School.Id, "Big school", null, May2027);

        PreviewedProposal second = f.Budget.Preview([f.Proposal.Id, rename.Id], May2027).Value.Proposals[1];

        second.Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(f.School.Id),
            c => c.TriggerName.ShouldBe("School"),
            c => c.ProposalName.ShouldBe("Move"),
            c => c.LineId.ShouldBeNull(),
            c => c.LineName.ShouldBeNull());
    }

    [Test]
    [Arguments(11)]
    [Arguments(6)]
    public void AMoveAndAnotherProposalsChangeThatFollowsTheTriggerWorkTogether(int month)
    {
        Fixture f = NewFixture();
        Move(f, month);
        Proposal follower = f.Budget.CreateProposal("Follower").Value;
        f.Budget.StageConditionalChange(follower.Id, f.Water.Id, f.School.Id, 10m, null).IsSuccess.ShouldBeTrue();
        Proposal june = f.Budget.CreateProposal("June").Value;
        f.Budget.StageOverride(june.Id, f.Water.Id, 6, Rand(1), May2027);

        PlanPreview moveFirst = f.Budget.Preview([f.Proposal.Id, follower.Id], May2027).Value;
        PlanPreview moveSecond = f.Budget.Preview([follower.Id, f.Proposal.Id], May2027).Value;
        PlanPreview all = f.Budget.Preview([follower.Id, june.Id, f.Proposal.Id], May2027).Value;

        moveFirst.Proposals.ShouldAllBe(p => !p.IsBlocked);
        moveSecond.Proposals.ShouldAllBe(p => !p.IsBlocked);
        AmountsOf(Previewed(moveFirst, "Water")).ShouldBe(AmountsOf(Previewed(moveSecond, "Water")));
        AmountsOf(Previewed(moveFirst, "Water")).ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= month ? 330m : 300m)]);

        // Moved to June, the follower's change would reach the month another proposal overrides
        all.Proposals[2].IsBlocked.ShouldBe(month == 6);
    }

    // ---- commit

    [Test]
    public void CommittingAddsMovesAndRenamesTriggersBeforeTheChangesThatFollowThem()
    {
        Fixture f = WithEffects();
        TriggerId job = f.Budget.StageNewTrigger(f.Proposal.Id, "New job", 6, May2027).Value.NewTriggerId!.Value;
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, job, null, Rand(50));
        f.Budget.StageTriggerChange(f.Proposal.Id, f.School.Id, "Big school", 10, May2027);
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;
        f.Budget.ClearDomainEvents();

        IReadOnlyList<CommittedLine> committed = f.Budget.CommitProposal(f.Proposal.Id, May2027).Value;

        Trigger added = f.Budget.Triggers.Single(t => t.Name == "New job");
        added.ExpectedMonth.ShouldBe(6);
        f.Water.ConditionalChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(added.Id);
        f.School.Name.ShouldBe("Big school");
        f.School.ExpectedMonth.ShouldBe(10);
        committed.Select(c => c.LineId).ShouldBe([f.Water.Id]);
        f.Budget.DomainEvents.OfType<TriggerAddedEvent>().ShouldHaveSingleItem().TriggerId.ShouldBe(added.Id);
        f.Budget.DomainEvents.OfType<TriggerChangedEvent>().ShouldHaveSingleItem().ExpectedMonth.ShouldBe(10);
        foreach (PreviewedLine line in preview.Lines)
        {
            StoredOf(f.Budget.Lines.Single(l => l.Name == line.Name)).ShouldBe(AmountsOf(line), line.Name);
        }
    }

    [Test]
    public void AMonthThatHasSinceFrozenBecomesTheFirstOpenOne()
    {
        Fixture f = WithEffects();
        TriggerId job = f.Budget.StageNewTrigger(f.Proposal.Id, "New job", 6, May2027).Value.NewTriggerId!.Value;
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, job, 10m, null);
        Move(f, 9);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], October2027).Value;
        f.Budget.CommitProposal(f.Proposal.Id, October2027).IsSuccess.ShouldBeTrue();

        AmountsOf(Previewed(preview, "Water")).ShouldBe([300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 330m, 330m, 330m]);
        preview.Triggers.Select(t => t.ExpectedMonth).ShouldBe([10, 10]);
        StoredOf(f.Water).ShouldBe(AmountsOf(Previewed(preview, "Water")));
        StoredOf(f.Rates).ShouldBe(AmountsOf(Previewed(preview, "Rates")));
        f.Budget.Triggers.Select(t => t.ExpectedMonth).ShouldBe([10, 10]);
    }

    [Test]
    public void ACommitIsRefusedAndChangesNothingWhenSharesNoLongerFit()
    {
        Fixture f = WithEffects();
        Move(f, 11);
        f.Budget.StageNewTrigger(f.Proposal.Id, "New job", 6, May2027);
        f.Budget.SetRentalShare(f.Rates.Id, Cottage, 9, 0m, May2027, Units).IsSuccess.ShouldBeTrue();
        f.Budget.SetRentalShare(f.Rates.Id, Flat, 9, 80m, May2027, Units).IsSuccess.ShouldBeTrue();

        f.Budget.CommitProposal(f.Proposal.Id, May2027).Error.ShouldBeOfType<InvalidRentalShareError>();

        f.Budget.Triggers.ShouldHaveSingleItem().ExpectedMonth.ShouldBe(8);
        f.Budget.Proposals.ShouldContain(f.Proposal);
    }

    // ---- year copy

    [Test]
    public void YearCopyCarriesTriggersAndLeavesOutAChangeOfOneThatHasHappened()
    {
        Fixture f = NewFixture();
        TriggerId bonus = f.Budget.AddTrigger("Bonus", 12, May2027).Value.Id;
        TriggerId job = f.Budget.StageNewTrigger(f.Proposal.Id, "New job", 6, May2027).Value.NewTriggerId!.Value;
        f.Budget.StageNewTrigger(f.Proposal.Id, "Holiday", 11, May2027);
        f.Budget.StageConditionalChange(f.Proposal.Id, f.Water.Id, job, 10m, null);
        f.Budget.StageTriggerChange(f.Proposal.Id, bonus, "Big bonus", 7, May2027);
        Move(f, 11);

        BudgetAggregate next = f.Budget.CopyToNextYear([new TriggerChoice(f.School.Id, Realized: true)], October2027).Value;

        IReadOnlyList<ProposalChange> carried = next.Proposals.ShouldHaveSingleItem().Changes;
        carried.Select(c => (c.Kind, c.TriggerName, c.Month)).ShouldBe(
        [
            (ProposalChangeKind.NewTrigger, "New job", 1),
            (ProposalChangeKind.NewTrigger, "Holiday", 11),
            (ProposalChangeKind.ConditionalChange, null, null),
            (ProposalChangeKind.TriggerChange, "Big bonus", 1)
        ]);
        carried[2].TriggerId.ShouldBe(carried[0].NewTriggerId);
        carried[3].TriggerId.ShouldBe(next.Triggers.Single().Id);
        next.FoldedProposalChanges.ShouldBeEmpty();
        next.Preview([next.Proposals.Single().Id], new DateOnly(2028, 1, 1)).Value.Proposals.Single().IsBlocked.ShouldBeFalse();
    }

    // ---- helpers

    private static void ItShouldCommitWhatThePreviewShowed(Fixture f, PlanPreview preview)
    {
        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine previewed in preview.Lines)
        {
            Line line = f.Budget.Lines.Single(l => l.Name == previewed.Name);
            StoredOf(line).ShouldBe(AmountsOf(previewed), previewed.Name);
            foreach (ProposedPayers payers in previewed.Payers)
            {
                line.PayersFor(payers.Month, f.Budget.TriggerMonths).ShouldBe(payers.Payers, ignoreOrder: true);
            }

            foreach (ProposedRentalShares shares in previewed.RentalShares)
            {
                line.RentalShareFor(Cottage, shares.Month, f.Budget.TriggerMonths).ShouldBe(shares.Shares.SingleOrDefault()?.Percent ?? 0m);
            }
        }
    }

    private static Result<ProposalChange, BudgetError> Move(Fixture f, int month) =>
        f.Budget.StageTriggerChange(f.Proposal.Id, f.School.Id, null, month, May2027);

    private static PreviewedLine Previewed(PlanPreview preview, string name) => preview.Lines.Single(l => l.Name == name);

    private static decimal[] AmountsOf(PreviewedLine line) => [.. line.Months.Select(m => m.Amount.Amount)];

    private static decimal[] StoredOf(Line line) =>
        [.. Enumerable.Range(1, 12).Select(month => line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)];

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    // From School's month Rates rises by R200, Ben pays it in place of Anna and the cottage carries half
    private static Fixture WithEffects()
    {
        Fixture f = NewFixture();
        f.Budget.AddConditionalChange(f.Rates.Id, f.School.Id, null, Rand(200), May2027).IsSuccess.ShouldBeTrue();
        f.Budget.AddTriggeredPayers(f.Rates.Id, f.School.Id, [new Payer(Ben, 100)], May2027, Members).IsSuccess.ShouldBeTrue();
        f.Budget.AddTriggeredRentalShare(f.Rates.Id, f.School.Id, Cottage, 50m, May2027, Units).IsSuccess.ShouldBeTrue();
        return f;
    }

    // Rates plans R1 000 and Water R300 all year, and Tithe is 10% of Rates. School is expected in August, and the
    // proposal, Move, is empty
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = AddLine("Rates");
        Line water = AddLine("Water");
        Line tithe = AddLine("Tithe");
        budget.Commit(1, [new LineAmount(rates.Id, Rand(1_000)), new LineAmount(water.Id, Rand(300))], January2027).IsSuccess.ShouldBeTrue();
        budget.SetPercentage(tithe.Id, Percentage.Create(10m, PercentageBase.OfLine(rates.Id)).Value, January2027).IsSuccess.ShouldBeTrue();
        Trigger school = budget.AddTrigger("School", 8, May2027).Value;

        return new Fixture(budget, rates, water, tithe, school, budget.CreateProposal("Move").Value);

        Line AddLine(string name) => budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
    }

    private sealed record Fixture(BudgetAggregate Budget, Line Rates, Line Water, Line Tithe, Trigger School, Proposal Proposal);
}
