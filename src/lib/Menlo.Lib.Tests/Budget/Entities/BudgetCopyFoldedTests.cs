using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Year copy remembers what it folds: next year's budget records each trigger that had happened, what it did on each
/// line it touched, what each of those lines started from with and without it, and the proposal changes it dismissed.
/// </summary>
public sealed class BudgetCopyFoldedTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly IReadOnlySet<UserId> Members = new HashSet<UserId> { Anna, Ben };
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat };
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void OneFoldedTriggerIsRecordedWithItsEffectOnEachLineItTouched()
    {
        (BudgetAggregate budget, Line rates, Line untouched, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        TriggeredPayerChange payers = budget.AddTriggeredPayers(rates.Id, school.Id, [new Payer(Anna, 60), new Payer(Ben, 40)], May2027, Members).Value;
        budget.SetRentalShare(rates.Id, Flat, 6, 10m, May2027, Units);
        budget.AddTriggeredRentalShare(rates.Id, school.Id, Flat, 25m, May2027, Units);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line copy = next.Lines.Single(l => l.Name == "Rates");
        FoldedTrigger folded = next.FoldedTriggers.Single();

        ItShouldRecordTheTrigger();
        ItShouldRecordTheEffectOnTheLine();
        ItShouldRecordTheBaselineWithAndWithoutIt();
        ItShouldRecordThePayersWithAndWithoutIt();
        ItShouldRecordTheRentalShareWithAndWithoutIt();
        ItShouldRecordNothingOnALineItDidntTouch();

        void ItShouldRecordTheTrigger() => folded.ShouldSatisfyAllConditions(
            f => f.Name.ShouldBe("New school"),
            f => f.ExpectedMonth.ShouldBe(8),
            f => f.SourceTriggerId.ShouldBe(school.Id),
            f => f.BudgetId.ShouldBe(next.Id));

        void ItShouldRecordTheEffectOnTheLine()
        {
            FoldedLineEffect effect = copy.FoldedEffects.ShouldHaveSingleItem();
            effect.FoldedTriggerId.ShouldBe(folded.Id);
            effect.ConditionalChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                c => c.Percent.ShouldBe(10m),
                c => c.Amount.ShouldBeNull());
            effect.PayerChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                c => c.Sequence.ShouldBe(payers.Sequence),
                c => c.Payers.ShouldBe([new Payer(Anna, 60), new Payer(Ben, 40)], ignoreOrder: true));
            effect.RentalShares.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                s => s.RentalUnitId.ShouldBe(Flat),
                s => s.Percent.ShouldBe(25m),
                s => s.Sequence.ShouldBe(1));
        }

        void ItShouldRecordTheBaselineWithAndWithoutIt() => copy.FoldedBase.ShouldNotBeNull().ShouldSatisfyAllConditions(
            b => b.UnfoldedBaseline.ShouldBe(Rand(1000)),
            b => b.FoldedBaseline.ShouldBe(Rand(1100)),
            _ => copy.Changes.Single().Amount.ShouldBe(Rand(1100)));

        void ItShouldRecordThePayersWithAndWithoutIt() => copy.FoldedBase!.ShouldSatisfyAllConditions(
            b => b.UnfoldedPayers.ShouldBe([new Payer(Anna, 100)]),
            b => b.FoldedPayers.ShouldBe([new Payer(Anna, 60), new Payer(Ben, 40)], ignoreOrder: true),
            _ => copy.Payers.ShouldBe(copy.FoldedBase!.FoldedPayers, ignoreOrder: true));

        void ItShouldRecordTheRentalShareWithAndWithoutIt() => copy.FoldedBase!.ShouldSatisfyAllConditions(
            b => b.UnfoldedRentalShares.ShouldBe(new Dictionary<RentalUnitId, decimal> { [Flat] = 10m }),
            b => b.FoldedRentalShares.ShouldBe(new Dictionary<RentalUnitId, decimal> { [Flat] = 25m }));

        void ItShouldRecordNothingOnALineItDidntTouch() => next.Lines.Single(l => l.Name == "Water").ShouldSatisfyAllConditions(
            l => l.FoldedEffects.ShouldBeEmpty(),
            l => l.FoldedBase.ShouldBeNull());
    }

    [Test]
    public void TwoFoldedTriggersOnOneLineRecordTheUnfoldedBaselineOnceAndEachEffectInItsOrder()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(triggerMonth: 8);
        Trigger job = budget.AddTrigger("New job", 10, May2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, -50m, null, May2027);
        budget.AddConditionalChange(rates.Id, job.Id, null, Rand(-800), May2027);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true), new TriggerChoice(job.Id, true)], May2027).Value;
        Line copy = next.Lines.Single(l => l.Name == "Rates");
        FoldedTriggerId schoolFolded = next.FoldedTriggers.Single(f => f.SourceTriggerId == school.Id).Id;
        FoldedTriggerId jobFolded = next.FoldedTriggers.Single(f => f.SourceTriggerId == job.Id).Id;

        ItShouldRecordBothTriggers();
        ItShouldRecordTheBaselineOnceWithTheClampAtZero();
        ItShouldRecordEachEffectWithItsPositionOnTheLine();

        void ItShouldRecordBothTriggers() => next.FoldedTriggers.Count.ShouldBe(2);

        // R1000 less 50% is R500, and R800 off that would be below R0
        void ItShouldRecordTheBaselineOnceWithTheClampAtZero() => copy.FoldedBase.ShouldNotBeNull().ShouldSatisfyAllConditions(
            b => b.UnfoldedBaseline.ShouldBe(Rand(1000)),
            b => b.FoldedBaseline.ShouldBe(Rand(0)),
            _ => copy.Changes.Single().Amount.ShouldBe(Rand(0)));

        void ItShouldRecordEachEffectWithItsPositionOnTheLine()
        {
            copy.FoldedEffects.Count.ShouldBe(2);
            FoldedLineEffect first = copy.FoldedEffects.Single(e => e.FoldedTriggerId == schoolFolded);
            FoldedLineEffect second = copy.FoldedEffects.Single(e => e.FoldedTriggerId == jobFolded);
            first.ConditionalChanges.Single().ShouldSatisfyAllConditions(c => c.Position.ShouldBe(0), c => c.Percent.ShouldBe(-50m));
            second.ConditionalChanges.Single().ShouldSatisfyAllConditions(c => c.Position.ShouldBe(1), c => c.Amount.ShouldBe(Rand(-800)));
        }
    }

    [Test]
    public void ATriggerStillExpectedIsCarriedNotFoldedAndRecordsNothing()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        budget.AddTriggeredPayers(rates.Id, school.Id, [new Payer(Anna, 60), new Payer(Ben, 40)], May2027, Members);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, false)], May2027).Value;

        next.Triggers.ShouldHaveSingleItem();
        next.FoldedTriggers.ShouldBeEmpty();
        next.FoldedProposalChanges.ShouldBeEmpty();
        next.Lines.ShouldAllBe(l => l.FoldedEffects.Count == 0 && l.FoldedBase == null);
    }

    [Test]
    public void ATriggerChosenAsHappenedAtCopyTimeWhileStoredExpectedIsRecordedLikeOneTickedEarlier()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(triggerMonth: 8);
        Trigger job = budget.AddTrigger("New job", 10, May2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        budget.AddConditionalChange(rates.Id, job.Id, 10m, null, May2027);
        budget.RealizeTrigger(school.Id);

        // The job is still expected here; the checklist says it has happened
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(job.Id, true)], May2027).Value;

        next.FoldedTriggers.Select(f => f.Name).ShouldBe(["New school", "New job"], ignoreOrder: true);
        next.Triggers.ShouldBeEmpty();
        next.Lines.Single(l => l.Name == "Rates").FoldedEffects.Count.ShouldBe(2);
    }

    [Test]
    public void AFoldedTriggerThatDidNothingOnAnyLineIsStillRecorded()
    {
        (BudgetAggregate budget, _, _, Trigger school) = Setup(triggerMonth: 8);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;

        next.FoldedTriggers.ShouldHaveSingleItem().Name.ShouldBe("New school");
        next.Lines.ShouldAllBe(l => l.FoldedEffects.Count == 0 && l.FoldedBase == null);
    }

    [Test]
    public void AConditionalChangeDismissedFromAProposalIsRecordedAndOneCarriedWithAnExpectedTriggerIsNot()
    {
        (BudgetAggregate budget, Line rates, Line water, Trigger school) = Setup(triggerMonth: 8);
        Trigger job = budget.AddTrigger("New job", 10, May2027).Value;
        Proposal proposal = budget.CreateProposal("Ideas").Value;
        budget.StageConditionalChange(proposal.Id, rates.Id, school.Id, 5m, null);
        budget.StageConditionalChange(proposal.Id, water.Id, school.Id, null, Rand(30));
        budget.StageConditionalChange(proposal.Id, water.Id, job.Id, 7m, null);

        BudgetAggregate next = budget.CopyToNextYear(
            [new TriggerChoice(school.Id, true), new TriggerChoice(job.Id, false)], May2027).Value;
        Proposal copy = next.Proposals.Single();
        FoldedTrigger folded = next.FoldedTriggers.Single();

        ItShouldCarryOnlyTheChangeWithTheExpectedTrigger();
        ItShouldRecordEachDismissedChange();

        void ItShouldCarryOnlyTheChangeWithTheExpectedTrigger() => copy.Changes.ShouldHaveSingleItem().Percent.ShouldBe(7m);

        void ItShouldRecordEachDismissedChange()
        {
            next.FoldedProposalChanges.Count.ShouldBe(2);
            next.FoldedProposalChanges.ShouldAllBe(c => c.ProposalId == copy.Id && c.FoldedTriggerId == folded.Id && c.BudgetId == next.Id);

            FoldedProposalChange onRates = next.FoldedProposalChanges.Single(c => c.LineId == next.Lines.Single(l => l.Name == "Rates").Id);
            onRates.ShouldSatisfyAllConditions(c => c.Percent.ShouldBe(5m), c => c.Amount.ShouldBeNull(), c => c.Position.ShouldBe(1));

            FoldedProposalChange onWater = next.FoldedProposalChanges.Single(c => c.LineId == next.Lines.Single(l => l.Name == "Water").Id);
            onWater.ShouldSatisfyAllConditions(c => c.Percent.ShouldBeNull(), c => c.Amount.ShouldBe(Rand(30)), c => c.Position.ShouldBe(2));
        }
    }

    [Test]
    public void ABudgetMadeAnyOtherWayHasNoFoldedRecords()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        budget.RealizeTrigger(school.Id);

        budget.ShouldSatisfyAllConditions(
            b => b.FoldedTriggers.ShouldBeEmpty(),
            b => b.FoldedProposalChanges.ShouldBeEmpty(),
            b => b.Lines.ShouldAllBe(l => l.FoldedEffects.Count == 0 && l.FoldedBase == null));
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static (BudgetAggregate Budget, Line Rates, Line Water, Trigger Trigger) Setup(int triggerMonth)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = AddLine(budget, home, "Rates");
        Line water = AddLine(budget, home, "Water");
        budget.Commit(5, [new LineAmount(rates.Id, Rand(1000)), new LineAmount(water.Id, Rand(300))], May2027);
        Trigger trigger = budget.AddTrigger("New school", triggerMonth, May2027).Value;
        budget.ClearDomainEvents();
        return (budget, rates, water, trigger);
    }

    private static Line AddLine(BudgetAggregate budget, Category category, string name) => budget.AddLine(
        new NewLine(category.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        new HashSet<BeneficiaryTagId>()).Value;
}
