using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// A budget's triggers: adding, moving, renaming, realizing and removing them, with the current month pinned.
/// </summary>
public sealed class BudgetTriggerTests
{
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void AddingATriggerKeepsItExpectedInItsMonth()
    {
        BudgetAggregate budget = NewBudget();

        Result<Trigger, BudgetError> result = budget.AddTrigger("  New school  ", 8, May2027);

        ItShouldBeExpected();
        ItShouldTrimTheName();
        ItShouldBeInTheBudget();
        ItShouldAnnounceIt();

        void ItShouldBeExpected() => result.Value.ShouldSatisfyAllConditions(
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.ExpectedMonth.ShouldBe(8));

        void ItShouldTrimTheName() => result.Value.Name.ShouldBe("New school");

        void ItShouldBeInTheBudget() => budget.Triggers.ShouldHaveSingleItem().Id.ShouldBe(result.Value.Id);

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<TriggerAddedEvent>().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.BudgetId.ShouldBe(budget.Id),
            e => e.TriggerId.ShouldBe(result.Value.Id),
            e => e.ExpectedMonth.ShouldBe(8));
    }

    [Test]
    public void ATriggerCanBeExpectedInTheCurrentMonth()
    {
        BudgetAggregate budget = NewBudget();

        Result<Trigger, BudgetError> result = budget.AddTrigger("Bonus", 5, May2027);

        result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void ATriggerNeedsAName(string? name)
    {
        BudgetAggregate budget = NewBudget();

        Result<Trigger, BudgetError> result = budget.AddTrigger(name, 8, May2027);

        result.Error.ShouldBeOfType<InvalidTriggerNameError>();
        budget.Triggers.ShouldBeEmpty();
    }

    [Test]
    public void ATriggerNameCanBeAtMostNinetyCharacters()
    {
        BudgetAggregate budget = NewBudget();

        Result<Trigger, BudgetError> atTheLimit = budget.AddTrigger(new string('a', Trigger.MaxNameLength), 8, May2027);
        Result<Trigger, BudgetError> overTheLimit = budget.AddTrigger(new string('a', Trigger.MaxNameLength + 1), 8, May2027);

        atTheLimit.IsSuccess.ShouldBeTrue();
        overTheLimit.Error.ShouldBeOfType<InvalidTriggerNameError>();
        budget.Triggers.Count.ShouldBe(1);
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public void ATriggerNeedsARealMonth(int month)
    {
        BudgetAggregate budget = NewBudget();

        Result<Trigger, BudgetError> result = budget.AddTrigger("Bonus", month, May2027);

        result.Error.ShouldBeOfType<InvalidMonthError>();
        budget.Triggers.ShouldBeEmpty();
    }

    [Test]
    public void ATriggerCantBeExpectedInAFrozenMonth()
    {
        BudgetAggregate budget = NewBudget();

        Result<Trigger, BudgetError> result = budget.AddTrigger("Bonus", 4, May2027);

        result.Error.ShouldBeOfType<TriggerMonthFrozenError>().Month.ShouldBe(4);
        budget.Triggers.ShouldBeEmpty();
    }

    [Test]
    public void MovingATriggerKeepsItsIdAndState()
    {
        BudgetAggregate budget = NewBudget();
        Trigger trigger = budget.AddTrigger("New school", 8, May2027).Value;
        budget.ClearDomainEvents();

        Result<Trigger, BudgetError> result = budget.UpdateTrigger(trigger.Id, null, 10, May2027);

        ItShouldMoveIt();
        ItShouldKeepTheNameAndState();
        ItShouldAnnounceIt();

        void ItShouldMoveIt() => result.Value.ExpectedMonth.ShouldBe(10);

        void ItShouldKeepTheNameAndState() => result.Value.ShouldSatisfyAllConditions(
            t => t.Id.ShouldBe(trigger.Id),
            t => t.Name.ShouldBe("New school"),
            t => t.State.ShouldBe(TriggerState.Expected));

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBeOfType<TriggerChangedEvent>().ExpectedMonth.ShouldBe(10);
    }

    [Test]
    public void ATriggerCantMoveBeforeTheCurrentMonth()
    {
        BudgetAggregate budget = NewBudget();
        Trigger trigger = budget.AddTrigger("New school", 8, May2027).Value;

        Result<Trigger, BudgetError> result = budget.UpdateTrigger(trigger.Id, "Renamed", 4, May2027);

        result.Error.ShouldBeOfType<TriggerMonthFrozenError>();
        trigger.ShouldSatisfyAllConditions(
            t => t.ExpectedMonth.ShouldBe(8),
            t => t.Name.ShouldBe("New school"));
    }

    [Test]
    public void ATriggerCanBeRenamed()
    {
        BudgetAggregate budget = NewBudget();
        Trigger trigger = budget.AddTrigger("New school", 8, May2027).Value;

        Result<Trigger, BudgetError> result = budget.UpdateTrigger(trigger.Id, " Big school ", null, May2027);

        result.Value.ShouldSatisfyAllConditions(
            t => t.Name.ShouldBe("Big school"),
            t => t.ExpectedMonth.ShouldBe(8));
    }

    [Test]
    public void ABlankRenameIsRefusedAndChangesNothing()
    {
        BudgetAggregate budget = NewBudget();
        Trigger trigger = budget.AddTrigger("New school", 8, May2027).Value;

        Result<Trigger, BudgetError> result = budget.UpdateTrigger(trigger.Id, " ", 10, May2027);

        result.Error.ShouldBeOfType<InvalidTriggerNameError>();
        trigger.ExpectedMonth.ShouldBe(8);
    }

    [Test]
    public void ChangingNothingAnnouncesNothing()
    {
        BudgetAggregate budget = NewBudget();
        Trigger trigger = budget.AddTrigger("New school", 8, May2027).Value;
        budget.ClearDomainEvents();

        Result<Trigger, BudgetError> result = budget.UpdateTrigger(trigger.Id, "New school", 8, May2027);

        result.IsSuccess.ShouldBeTrue();
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void RealizingATriggerFixesItWithoutMovingIt()
    {
        BudgetAggregate budget = NewBudget();
        Trigger trigger = budget.AddTrigger("New school", 8, May2027).Value;
        budget.ClearDomainEvents();

        Result<Trigger, BudgetError> result = budget.RealizeTrigger(trigger.Id);

        result.Value.ShouldSatisfyAllConditions(
            t => t.State.ShouldBe(TriggerState.Realized),
            t => t.ExpectedMonth.ShouldBe(8));
        budget.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<TriggerRealizedEvent>().TriggerId.ShouldBe(trigger.Id);
    }

    [Test]
    public void RealizingATriggerAgainChangesNothing()
    {
        BudgetAggregate budget = NewBudget();
        Trigger trigger = budget.AddTrigger("New school", 8, May2027).Value;
        budget.RealizeTrigger(trigger.Id);
        budget.ClearDomainEvents();

        Result<Trigger, BudgetError> result = budget.RealizeTrigger(trigger.Id);

        result.Value.State.ShouldBe(TriggerState.Realized);
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void RemovingATriggerTakesItOutOfTheBudget()
    {
        BudgetAggregate budget = NewBudget();
        Trigger keep = budget.AddTrigger("Bonus", 6, May2027).Value;
        Trigger remove = budget.AddTrigger("New school", 8, May2027).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveTrigger(remove.Id);

        result.IsSuccess.ShouldBeTrue();
        budget.Triggers.ShouldHaveSingleItem().Id.ShouldBe(keep.Id);
        budget.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<TriggerRemovedEvent>().TriggerId.ShouldBe(remove.Id);
    }

    [Test]
    public void ATriggerTheBudgetDoesntHaveIsNotFound()
    {
        BudgetAggregate budget = NewBudget();
        TriggerId missing = TriggerId.NewId();

        budget.UpdateTrigger(missing, "Name", null, May2027).Error.ShouldBeOfType<TriggerNotFoundError>();
        budget.RealizeTrigger(missing).Error.ShouldBeOfType<TriggerNotFoundError>();
        budget.RemoveTrigger(missing).Error.ShouldBeOfType<TriggerNotFoundError>();
    }

    private static BudgetAggregate NewBudget() => BudgetAggregate.Create(2027).Value;
}
