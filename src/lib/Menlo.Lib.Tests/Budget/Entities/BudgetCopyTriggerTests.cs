using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Year copy and triggers: a trigger that has happened folds its conditional changes into next year's baseline, and one
/// still expected carries, with a passed month moving to January.
/// </summary>
public sealed class BudgetCopyTriggerTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly July2027 = new(2027, 7, 1);

    [Test]
    public void ATriggerThatHappenedFoldsItsChangeIntoNextYearsBaseline()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value;
        Line copy = next.Lines.Single();

        ItShouldPlanTheRaisedAmountAllYear();
        ItShouldStartTheBaselineAtTheRaisedAmount();
        ItShouldNotCarryTheTriggerOrItsChange();

        void ItShouldPlanTheRaisedAmountAllYear() => Planned(copy).ShouldAllBe(amount => amount == 1100m);

        void ItShouldStartTheBaselineAtTheRaisedAmount() => copy.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Month.ShouldBe(1),
            c => c.Amount.Amount.ShouldBe(1100m));

        void ItShouldNotCarryTheTriggerOrItsChange() => next.ShouldSatisfyAllConditions(
            n => n.Triggers.ShouldBeEmpty(),
            _ => copy.ConditionalChanges.ShouldBeEmpty());
    }

    [Test]
    public void ATriggerStillExpectedCarriesWithItsChangeInTheSameMonth()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, false)], May2027).Value;
        Line copy = next.Lines.Single();
        Trigger carried = next.Triggers.Single();

        ItShouldCarryTheTriggerAsExpectedInTheSameMonth();
        ItShouldGiveItANewId();
        ItShouldCarryTheChangeFollowingTheNewTrigger();
        ItShouldStartTheBaselineBeforeTheChange();
        ItShouldPlanTheChangeFromTheTriggersMonth();

        void ItShouldCarryTheTriggerAsExpectedInTheSameMonth() => carried.ShouldSatisfyAllConditions(
            t => t.Name.ShouldBe("New school"),
            t => t.ExpectedMonth.ShouldBe(8),
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.BudgetId.ShouldBe(next.Id));

        void ItShouldGiveItANewId() => carried.Id.ShouldNotBe(school.Id);

        void ItShouldCarryTheChangeFollowingTheNewTrigger() => copy.ConditionalChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(carried.Id),
            c => c.Percent.ShouldBe(10m),
            c => c.Id.ShouldNotBe(water.ConditionalChanges.Single().Id));

        void ItShouldStartTheBaselineBeforeTheChange() => copy.Changes.Single().Amount.Amount.ShouldBe(1000m);

        void ItShouldPlanTheChangeFromTheTriggersMonth() => Planned(copy)
            .ShouldBe([1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m]);
    }

    [Test]
    public void ATriggerWhoseMonthHasPassedMovesToJanuary()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 5);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);

        // In July, May is behind us and the trigger never happened
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, false)], July2027).Value;

        next.Triggers.Single().ExpectedMonth.ShouldBe(1);
        Planned(next.Lines.Single()).ShouldAllBe(amount => amount == 1100m);
    }

    [Test]
    public void ATriggerInTheCurrentMonthHasntPassedAndKeepsItsMonth()
    {
        (BudgetAggregate budget, _, Trigger school) = Setup(triggerMonth: 5);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, false)], May2027).Value;

        next.Triggers.Single().ExpectedMonth.ShouldBe(5);
    }

    [Test]
    public void AFoldedChangeSitsOnTheYearlyChangeAndTheYearlyChangeIsPlannedAgain()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddYearlyChange(water.Id, 6, 10m, null, May2027);
        budget.AddConditionalChange(water.Id, school.Id, null, Rand(100), May2027);

        Line copy = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027).Value.Lines.Single();

        // December here is 1000 + 10% + R100 = 1200; next year starts there and rises again from June
        Planned(copy).ShouldBe([1200m, 1200m, 1200m, 1200m, 1200m, 1320m, 1320m, 1320m, 1320m, 1320m, 1320m, 1320m]);
    }

    [Test]
    public void OneTriggerCanFoldWhileAnotherCarriesOnTheSameLine()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        Trigger bonus = budget.AddTrigger("Raise", 10, May2027).Value;
        budget.AddConditionalChange(water.Id, school.Id, null, Rand(100), May2027);
        budget.AddConditionalChange(water.Id, bonus.Id, null, Rand(50), May2027);

        BudgetAggregate next = budget.CopyToNextYear(
            [new TriggerChoice(school.Id, true), new TriggerChoice(bonus.Id, false)],
            May2027).Value;
        Line copy = next.Lines.Single();

        next.Triggers.ShouldHaveSingleItem().Name.ShouldBe("Raise");
        Planned(copy).ShouldBe([1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1150m, 1150m, 1150m]);
    }

    [Test]
    public void ATriggerLeftOutOfTheChoicesKeepsWhatTheBudgetRecords()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        Trigger bonus = budget.AddTrigger("Raise", 10, May2027).Value;
        budget.AddConditionalChange(water.Id, school.Id, null, Rand(100), May2027);
        budget.AddConditionalChange(water.Id, bonus.Id, null, Rand(50), May2027);
        budget.RealizeTrigger(school.Id);

        BudgetAggregate next = budget.CopyToNextYear(null, May2027).Value;

        next.Triggers.ShouldHaveSingleItem().Name.ShouldBe("Raise");
        next.Lines.Single().Changes.Single().Amount.Amount.ShouldBe(1100m);
    }

    [Test]
    public void TheChecklistCanOverrideWhatTheBudgetRecords()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);
        budget.RealizeTrigger(school.Id);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, false)], May2027).Value;

        next.Triggers.ShouldHaveSingleItem().ExpectedMonth.ShouldBe(8);
        next.Lines.Single().Changes.Single().Amount.Amount.ShouldBe(1000m);
    }

    [Test]
    public void ACopyLeavesThisYearsTriggersAndChangesAsTheyWere()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);
        decimal[] before = Planned(water);

        budget.CopyToNextYear([new TriggerChoice(school.Id, true)], May2027);

        Planned(water).ShouldBe(before);
        budget.Triggers.ShouldHaveSingleItem().State.ShouldBe(TriggerState.Expected);
        water.ConditionalChanges.ShouldHaveSingleItem();
    }

    [Test]
    public void AChoiceForATriggerTheBudgetDoesntHaveIsRefused()
    {
        (BudgetAggregate budget, _, _) = Setup(triggerMonth: 8);
        TriggerId missing = TriggerId.NewId();

        Result<BudgetAggregate, BudgetError> result = budget.CopyToNextYear([new TriggerChoice(missing, true)], May2027);

        result.Error.ShouldBeOfType<TriggerNotFoundError>().TriggerId.ShouldBe(missing);
    }

    private static decimal[] Planned(Line line)
    {
        decimal[] months = new decimal[12];
        foreach (PlannedAmount planned in line.PlannedAmounts)
        {
            months[planned.Month - 1] = planned.Amount.Amount;
        }

        return months;
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static (BudgetAggregate Budget, Line Line, Trigger Trigger) Setup(int triggerMonth)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(5, [new LineAmount(line.Id, Rand(1000))], May2027);
        Trigger trigger = budget.AddTrigger("New school", triggerMonth, May2027).Value;
        budget.ClearDomainEvents();
        return (budget, line, trigger);
    }
}
