using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Putting back a trigger year copy folded into next year's budget. This year is 2027 with the current month May 2027,
/// so next year is entirely open.
/// </summary>
public sealed class BudgetUnfoldTriggerTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly IReadOnlySet<UserId> Members = new HashSet<UserId> { Anna, Ben };
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat, Cottage };
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly December2027 = new(2027, 12, 1);

    [Test]
    public void AFoldedPercentChangeGoesBackToTheUnfoldedBaselineAndTheTriggerIsExpectedWithItsChange()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(8);
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        FoldedTriggerId folded = next.FoldedTriggers.Single().Id;
        next.ClearDomainEvents();

        Result<Trigger, BudgetError> result = next.UnfoldTrigger(folded, May2027);
        Line line = next.Lines.Single(l => l.Name == "Rates");

        result.Value.ShouldSatisfyAllConditions(
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.Name.ShouldBe("New school"),
            t => t.ExpectedMonth.ShouldBe(8));
        next.Triggers.ShouldHaveSingleItem().Id.ShouldBe(result.Value.Id);
        line.Changes.Single().Amount.ShouldBe(Rand(1000));
        line.ConditionalChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(result.Value.Id),
            c => c.Percent.ShouldBe(10m));
        PlanOf(line).ShouldBe([1000, 1000, 1000, 1000, 1000, 1000, 1000, 1100, 1100, 1100, 1100, 1100]);
        next.FoldedTriggers.ShouldBeEmpty();
        line.FoldedEffects.ShouldBeEmpty();
        line.FoldedBase.ShouldBeNull();
        next.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<TriggerUnfoldedEvent>().ShouldSatisfyAllConditions(
            e => e.BudgetId.ShouldBe(next.Id),
            e => e.FoldedTriggerId.ShouldBe(folded),
            e => e.TriggerId.ShouldBe(result.Value.Id));
    }

    [Test]
    public void UnfoldingOneOfTwoFoldedTriggersLeavesTheOtherFoldedAndEqualsCopyingWithOnlyThatOneAsHappened()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(8);
        Trigger job = budget.AddTrigger("New job", 10, May2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, -50m, null, May2027);
        budget.AddConditionalChange(rates.Id, job.Id, null, Rand(-800), May2027);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true), new TriggerChoice(job.Id, true)], May2027).Value;
        BudgetAggregate onlyJob = budget.CopyToNextYear([new TriggerChoice(school.Id, false), new TriggerChoice(job.Id, true)], May2027).Value;
        next.Lines.Single(l => l.Name == "Rates").Changes.Single().Amount.ShouldBe(Rand(0));

        next.UnfoldTrigger(next.FoldedTriggers.Single(f => f.Name == "New school").Id, May2027).IsSuccess.ShouldBeTrue();

        Line line = next.Lines.Single(l => l.Name == "Rates");
        line.Changes.Single().Amount.ShouldBe(onlyJob.Lines.Single(l => l.Name == "Rates").Changes.Single().Amount);
        line.Changes.Single().Amount.ShouldBe(Rand(200));
        next.FoldedTriggers.ShouldHaveSingleItem().Name.ShouldBe("New job");
        line.FoldedEffects.ShouldHaveSingleItem();
        line.FoldedBase.ShouldNotBeNull().ShouldSatisfyAllConditions(
            b => b.UnfoldedBaseline.ShouldBe(Rand(1000)),
            b => b.FoldedBaseline.ShouldBe(Rand(200)));

        // The other one comes back in turn, from the stored value, with nothing left folded
        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027).IsSuccess.ShouldBeTrue();
        line.Changes.Single().Amount.ShouldBe(Rand(1000));
        line.FoldedBase.ShouldBeNull();
    }

    [Test]
    public void ABaselineTheHouseholdEditedIsKeptUnchangedAndTheTriggerStillComesBack()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(8);
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line line = next.Lines.Single(l => l.Name == "Rates");
        next.Commit(1, [new LineAmount(line.Id, Rand(1500))], May2027);

        Trigger trigger = next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027).Value;

        line.Changes.Single().Amount.ShouldBe(Rand(1500));
        line.ConditionalChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(trigger.Id);
    }

    [Test]
    public void ALaterEditToTheBaselineMeansAHandEditedJanuaryBaselineIsKeptUnchanged()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(8);
        budget.AddConditionalChange(rates.Id, school.Id, null, Rand(-900), May2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line line = next.Lines.Single(l => l.Name == "Rates");
        next.Commit(1, [new LineAmount(line.Id, Rand(50))], May2027);

        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027);

        line.Changes.Single().Amount.ShouldBe(Rand(50));
    }

    [Test]
    public void EditsMadeInNextYearAfterTheCopyStay()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(8);
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line line = next.Lines.Single(l => l.Name == "Rates");
        next.Commit(10, [new LineAmount(line.Id, Rand(1300))], May2027);
        next.Override(line.Id, 3, Rand(777), May2027);
        next.AddYearlyChange(line.Id, 6, 5m, null, May2027);

        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027);

        line.ShouldSatisfyAllConditions(
            l => l.Changes.Select(c => (c.Month, c.Amount.Amount)).OrderBy(c => c.Month).ShouldBe([(1, 1000m), (10, 1300m)]),
            l => l.Overrides.ShouldHaveSingleItem().Amount.ShouldBe(Rand(777)),
            l => l.YearlyChanges.ShouldHaveSingleItem().FromMonth.ShouldBe(6),
            l => l.PlannedAmounts.Single(p => p.Month == 3).Amount.ShouldBe(Rand(777)));
    }

    [Test]
    public void AnEventLinesAmountsStay()
    {
        (BudgetAggregate budget, _, _, Trigger school) = Setup(8);
        Line service = budget.AddLine(
            new NewLine(budget.Categories.First().Id, "Service", LineDirection.Expense, LineType.Event, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        budget.SetEventAmount(service.Id, 9, Rand(500), May2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line copy = next.Lines.Single(l => l.Name == "Service");
        next.SetEventAmount(copy.Id, 11, Rand(250), May2027);

        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027);

        copy.EventAmounts.Select(e => (e.Month, e.Amount.Amount)).OrderBy(e => e.Month).ShouldBe([(9, 500m), (11, 250m)]);
    }

    [Test]
    public void AWhoPaysSplitEqualToTheFoldedOneIsReplacedAndAHandSetOneIsKeptAndTheTriggeredChangeComesBackEither()
    {
        (BudgetAggregate budget, Line rates, Line water, Trigger school) = Setup(8);
        foreach (Line line in new[] { rates, water })
        {
            budget.AddTriggeredPayers(line.Id, school.Id, [new Payer(Anna, 60), new Payer(Ben, 40)], May2027, Members);
        }

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line nextRates = next.Lines.Single(l => l.Name == "Rates");
        Line nextWater = next.Lines.Single(l => l.Name == "Water");
        next.EditLine(nextWater.Id, new LineChanges(Payers: [new Payer(Anna, 10), new Payer(Ben, 90)]), Members, new HashSet<BeneficiaryTagId>());

        Trigger trigger = next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027).Value;

        nextRates.Payers.ShouldBe([new Payer(Anna, 100)]);
        nextWater.Payers.OrderBy(p => p.UserId.Value).ShouldBe([new Payer(Anna, 10), new Payer(Ben, 90)], ignoreOrder: true);
        foreach (Line line in new[] { nextRates, nextWater })
        {
            line.TriggeredPayerChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                c => c.TriggerId.ShouldBe(trigger.Id),
                c => c.Payers.ShouldBe([new Payer(Anna, 60), new Payer(Ben, 40)], ignoreOrder: true));
        }
    }

    [Test]
    public void ARentalShareEqualToTheFoldedOneIsReplacedAndAHandSetOneKeptUnitByUnit()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(8);
        budget.SetRentalShare(rates.Id, Flat, 6, 10m, May2027, Units);
        budget.AddTriggeredRentalShare(rates.Id, school.Id, Flat, 25m, May2027, Units);
        budget.AddTriggeredRentalShare(rates.Id, school.Id, Cottage, 30m, May2027, Units);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line line = next.Lines.Single(l => l.Name == "Rates");
        next.SetRentalShare(line.Id, Cottage, 1, 45m, May2027, Units);

        Trigger trigger = next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027).Value;

        line.RentalShares.Single(s => s.RentalUnitId == Flat).Percent.ShouldBe(10m);
        line.RentalShares.Single(s => s.RentalUnitId == Cottage).Percent.ShouldBe(45m);
        line.TriggeredRentalShares.Count.ShouldBe(2);
        line.TriggeredRentalShares.ShouldAllBe(s => s.TriggerId == trigger.Id);
    }

    [Test]
    public void ADismissedConditionalChangeIsBackInItsProposalAndOneWhoseProposalHasGoneIsSkipped()
    {
        (BudgetAggregate budget, Line rates, Line water, Trigger school) = Setup(8);
        Proposal kept = budget.CreateProposal("Ideas").Value;
        Proposal gone = budget.CreateProposal("Dropped").Value;
        budget.StageDatedChange(kept.Id, water.Id, 6, Rand(350));
        budget.StageConditionalChange(kept.Id, rates.Id, school.Id, 5m, null);
        budget.StageConditionalChange(gone.Id, rates.Id, school.Id, 6m, null);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Proposal ideas = next.Proposals.Single(p => p.Name == "Ideas");
        Proposal dropped = next.Proposals.Single(p => p.Name == "Dropped");
        next.DismissProposal(dropped.Id);

        Trigger trigger = next.UnfoldTrigger(next.FoldedTriggers.Single().Id, May2027).Value;

        ideas.Changes.Count.ShouldBe(2);
        ideas.Changes.Single(c => c.Kind == ProposalChangeKind.ConditionalChange).ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(trigger.Id),
            c => c.Percent.ShouldBe(5m),
            c => c.LineId.ShouldBe(next.Lines.Single(l => l.Name == "Rates").Id));
        ideas.Changes.Select(c => c.Position).Distinct().Count().ShouldBe(2);
        next.FoldedProposalChanges.ShouldBeEmpty();
        next.Proposals.ShouldHaveSingleItem();
    }

    [Test]
    public void ThePassedMonthOfTheTriggerLandsInJanuary()
    {
        (BudgetAggregate budget, Line rates, _, Trigger school) = Setup(8);
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, May2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;

        Trigger trigger = next.UnfoldTrigger(next.FoldedTriggers.Single().Id, December2027).Value;

        trigger.ExpectedMonth.ShouldBe(1);
        PlanOf(next.Lines.Single(l => l.Name == "Rates")).ShouldAllBe(m => m == 1100m);
    }

    [Test]
    public void AnUnknownFoldedTriggerIsNotFoundAndChangesNothing()
    {
        (BudgetAggregate budget, _, _, Trigger school) = Setup(8);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        next.ClearDomainEvents();
        FoldedTriggerId missing = FoldedTriggerId.NewId();

        Result<Trigger, BudgetError> result = next.UnfoldTrigger(missing, May2027);

        result.Error.ShouldBeOfType<TriggerNotFoldedError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.FoldedTriggerNotFound"),
            e => e.FoldedTriggerId.ShouldBe(missing));
        next.Triggers.ShouldBeEmpty();
        next.FoldedTriggers.ShouldHaveSingleItem();
        next.DomainEvents.ShouldBeEmpty();
    }

    private static List<decimal> PlanOf(Line line) => [.. line.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)];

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
