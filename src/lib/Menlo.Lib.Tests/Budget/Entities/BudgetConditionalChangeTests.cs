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
/// Conditional changes on a budget line, which start in their trigger's month and move with it, with the current month
/// pinned.
/// </summary>
public sealed class BudgetConditionalChangeTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void AConditionalChangeStartsInItsTriggersMonth()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.ClearDomainEvents();

        Result<ConditionalChange, BudgetError> result = budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);

        ItShouldRaiseTheLineFromTheTriggersMonth();
        ItShouldKeepTheRateAndTheTrigger();
        ItShouldAnnounceIt();

        void ItShouldRaiseTheLineFromTheTriggersMonth() => Planned(water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m]);

        void ItShouldKeepTheRateAndTheTrigger() => result.Value.ShouldSatisfyAllConditions(
            c => c.TriggerId.ShouldBe(school.Id),
            c => c.Percent.ShouldBe(10m),
            c => c.Amount.ShouldBeNull(),
            _ => water.ConditionalChanges.ShouldHaveSingleItem().Id.ShouldBe(result.Value.Id));

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineConditionalChangeAddedEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.LineId.ShouldBe(water.Id), e => e.TriggerId.ShouldBe(school.Id));
    }

    [Test]
    public void AnAmountAddsItFromTheTriggersMonthAndAFallNeverGoesBelowZero()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);

        budget.AddConditionalChange(water.Id, school.Id, null, Rand(250), May2027);
        decimal[] raised = Planned(water);
        budget.AddConditionalChange(water.Id, school.Id, null, Rand(-5000), May2027);

        raised.ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1250m, 1250m, 1250m, 1250m, 1250m]);
        Planned(water).Skip(7).ShouldAllBe(amount => amount == 0m);
    }

    [Test]
    public void MovingTheTriggerMovesTheChangeAndRecalculatesFromTheCurrentMonthOnly()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);

        Result<Trigger, BudgetError> moved = budget.UpdateTrigger(school.Id, null, 6, May2027);

        moved.IsSuccess.ShouldBeTrue();
        Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m]);
    }

    [Test]
    public void MovingTheTriggerLeavesFrozenMonthsAsTheyWere()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 5);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);
        DateOnly july = new(2027, 7, 1);

        budget.UpdateTrigger(school.Id, null, 9, july);

        // May and June are frozen from July's point of view and keep the raise they planned
        Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1100m, 1100m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m]);
    }

    [Test]
    public void ARealizedTriggersChangeStillApplies()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);
        decimal[] before = Planned(water);

        budget.RealizeTrigger(school.Id);
        budget.Commit(5, [Amount(water, 1000)], May2027);

        Planned(water).ShouldBe(before);
    }

    [Test]
    public void ItSitsOnTheYearlyChangesAndUnderAnOverride()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.AddYearlyChange(water.Id, 6, 10m, null, May2027);
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);
        budget.Override(water.Id, 9, Rand(50), May2027);

        Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1000m, 1100m, 1100m, 1210m, 50m, 1210m, 1210m, 1210m]);
        water.PlannedAmounts.Single(p => p.Month == 9).CalculatedAmount.Amount.ShouldBe(1210m);
    }

    [Test]
    public void ChangesOnTwoTriggersApplyInTheOrderOfTheirMonths()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        Trigger bonus = budget.AddTrigger("Raise", 6, May2027).Value;

        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);
        budget.AddConditionalChange(water.Id, bonus.Id, null, Rand(100), May2027);

        Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1000m, 1100m, 1100m, 1210m, 1210m, 1210m, 1210m, 1210m]);
    }

    [Test]
    public void RemovingAChangeRestoresTheLineFromTheCurrentMonth()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        ConditionalChange change = budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveConditionalChange(water.Id, change.Id, May2027);

        result.IsSuccess.ShouldBeTrue();
        water.ConditionalChanges.ShouldBeEmpty();
        Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m]);
        budget.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<LineConditionalChangeRemovedEvent>()
            .ConditionalChangeId.ShouldBe(change.Id);
    }

    [Test]
    public void ATriggerWithChangesCantBeRemovedUntilTheyAre()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        ConditionalChange change = budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027).Value;

        UnitResult<BudgetError> refused = budget.RemoveTrigger(school.Id);
        budget.RemoveConditionalChange(water.Id, change.Id, May2027);
        UnitResult<BudgetError> allowed = budget.RemoveTrigger(school.Id);

        refused.Error.ShouldBeOfType<TriggerHasConditionalChangesError>().TriggerId.ShouldBe(school.Id);
        allowed.IsSuccess.ShouldBeTrue();
        budget.Triggers.ShouldBeEmpty();
    }

    [Test]
    public void AnInvalidChangeIsRefusedAndChangesNothing()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);

        Result<ConditionalChange, BudgetError> neither = budget.AddConditionalChange(water.Id, school.Id, null, null, May2027);
        Result<ConditionalChange, BudgetError> both = budget.AddConditionalChange(water.Id, school.Id, 10m, Rand(5), May2027);
        Result<ConditionalChange, BudgetError> belowMinusHundred = budget.AddConditionalChange(water.Id, school.Id, -101m, null, May2027);
        Result<ConditionalChange, BudgetError> noLine = budget.AddConditionalChange(LineId.NewId(), school.Id, 10m, null, May2027);
        Result<ConditionalChange, BudgetError> noTrigger = budget.AddConditionalChange(water.Id, TriggerId.NewId(), 10m, null, May2027);

        new[] { neither, both, belowMinusHundred }.ShouldAllBe(r => r.Error is InvalidConditionalChangeError);
        noLine.Error.ShouldBeOfType<LineNotFoundError>();
        noTrigger.Error.ShouldBeOfType<TriggerNotFoundError>();
        water.ConditionalChanges.ShouldBeEmpty();
    }

    [Test]
    public void RemovingAMissingChangeIsRefused()
    {
        (BudgetAggregate budget, Line water, _) = Setup(triggerMonth: 8);

        budget.RemoveConditionalChange(water.Id, ConditionalChangeId.NewId(), May2027).Error
            .ShouldBeOfType<ConditionalChangeNotFoundError>();
        budget.RemoveConditionalChange(LineId.NewId(), ConditionalChangeId.NewId(), May2027).Error
            .ShouldBeOfType<LineNotFoundError>();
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

    private static LineAmount Amount(Line line, decimal amount) => new(line.Id, Rand(amount));

    private static (BudgetAggregate Budget, Line Line, Trigger Trigger) Setup(int triggerMonth)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(5, [Amount(line, 1000)], May2027);
        Trigger trigger = budget.AddTrigger("New school", triggerMonth, May2027).Value;
        budget.ClearDomainEvents();
        return (budget, line, trigger);
    }
}
