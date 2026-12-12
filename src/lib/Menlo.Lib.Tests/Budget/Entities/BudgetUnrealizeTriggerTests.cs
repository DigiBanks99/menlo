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
/// Putting a trigger that has happened back to expected, with the current month pinned to May 2027 unless a test says
/// otherwise.
/// </summary>
public sealed class BudgetUnrealizeTriggerTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly UserId Ben = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly July2027 = new(2027, 7, 1);
    private static readonly DateOnly January2028 = new(2028, 1, 1);
    private static readonly IReadOnlySet<UserId> Members = new HashSet<UserId> { Anna, Ben };
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat };
    private static readonly Payer[] AnnaAlone = [new(Anna, 100)];
    private static readonly Payer[] ThirtySeventy = [new(Anna, 30), new(Ben, 70)];

    [Test]
    public void ATriggerThatHappenedIsExpectedAgainWithItsNameAndMonth()
    {
        (BudgetAggregate budget, _, Trigger school) = Setup(triggerMonth: 8);
        budget.RealizeTrigger(school.Id);
        budget.ClearDomainEvents();

        Result<Trigger, BudgetError> result = budget.UnrealizeTrigger(school.Id, May2027);

        ItShouldBeExpectedAgain();
        ItShouldKeepItsNameAndMonth();
        ItShouldKeepItsEffects();
        ItShouldAnnounceIt();

        void ItShouldBeExpectedAgain() => result.Value.State.ShouldBe(TriggerState.Expected);

        void ItShouldKeepItsNameAndMonth() => result.Value.ShouldSatisfyAllConditions(
            t => t.Name.ShouldBe("New school"),
            t => t.ExpectedMonth.ShouldBe(8));

        void ItShouldKeepItsEffects() => budget.Lines.Single().ShouldSatisfyAllConditions(
            l => l.ConditionalChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(school.Id),
            l => l.TriggeredPayerChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(school.Id),
            l => l.TriggeredRentalShares.ShouldHaveSingleItem().TriggerId.ShouldBe(school.Id));

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<TriggerUnrealizedEvent>().ShouldSatisfyAllConditions(
            e => e.BudgetId.ShouldBe(budget.Id),
            e => e.TriggerId.ShouldBe(school.Id));
    }

    [Test]
    public void ATriggerThatIsAlreadyExpectedChangesNothing()
    {
        (BudgetAggregate budget, _, Trigger school) = Setup(triggerMonth: 8);

        Result<Trigger, BudgetError> result = budget.UnrealizeTrigger(school.Id, May2027);

        result.Value.State.ShouldBe(TriggerState.Expected);
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ATriggerTheBudgetDoesntHaveIsNotFound()
    {
        (BudgetAggregate budget, _, _) = Setup(triggerMonth: 8);
        TriggerId missing = TriggerId.NewId();

        budget.UnrealizeTrigger(missing, May2027).Error.ShouldBeOfType<TriggerNotFoundError>().TriggerId.ShouldBe(missing);
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ATriggerWhoseMonthHasPassedIsPutBackAndKeepsItsMonth()
    {
        (BudgetAggregate budget, _, Trigger school) = Setup(triggerMonth: 5);
        budget.RealizeTrigger(school.Id);

        Result<Trigger, BudgetError> result = budget.UnrealizeTrigger(school.Id, July2027);

        result.Value.ShouldSatisfyAllConditions(
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.ExpectedMonth.ShouldBe(5));
    }

    [Test]
    public void ABudgetWithNoOpenMonthRefusesAndChangesNothing()
    {
        (BudgetAggregate budget, _, Trigger school) = Setup(triggerMonth: 8);
        budget.RealizeTrigger(school.Id);
        budget.ClearDomainEvents();

        Result<Trigger, BudgetError> result = budget.UnrealizeTrigger(school.Id, January2028);

        result.Error.ShouldBeOfType<TriggerYearClosedError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.TriggerYearClosed"),
            e => e.Message.ShouldBe("That year is closed, so its triggers stay as they are."),
            e => e.Year.ShouldBe(2027));
        school.State.ShouldBe(TriggerState.Realized);
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ThePlanWhoPaysAndRentalSharesReadTheSameBeforeAndAfter()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.RealizeTrigger(school.Id);
        (decimal[] plan, string[] payers, decimal[] shares) = Read(budget, water);

        budget.UnrealizeTrigger(school.Id, May2027);

        (decimal[] planAfter, string[] payersAfter, decimal[] sharesAfter) = Read(budget, water);
        planAfter.ShouldBe(plan);
        payersAfter.ShouldBe(payers);
        sharesAfter.ShouldBe(shares);
        plan.ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m]);
        shares.ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 25m, 25m, 25m, 25m, 25m]);
    }

    [Test]
    public void ACopyOfATriggerPutBackCarriesItAsExpectedWithItsEffects()
    {
        (BudgetAggregate budget, Line water, Trigger school) = Setup(triggerMonth: 8);
        budget.RealizeTrigger(school.Id);
        budget.UnrealizeTrigger(school.Id, May2027);

        BudgetAggregate next = budget.CopyToNextYear(null, May2027).Value;
        Line copy = next.Lines.Single();
        Trigger carried = next.Triggers.Single();

        carried.ShouldSatisfyAllConditions(
            t => t.Name.ShouldBe("New school"),
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.ExpectedMonth.ShouldBe(8));
        copy.ShouldSatisfyAllConditions(
            l => l.ConditionalChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(carried.Id),
            l => l.TriggeredPayerChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(carried.Id),
            l => l.TriggeredRentalShares.ShouldHaveSingleItem().TriggerId.ShouldBe(carried.Id));
        water.ConditionalChanges.ShouldHaveSingleItem();
    }

    [Test]
    public void ACopyOfATriggerPutBackAfterItsMonthLandsInJanuary()
    {
        (BudgetAggregate budget, _, Trigger school) = Setup(triggerMonth: 5);
        budget.RealizeTrigger(school.Id);
        budget.UnrealizeTrigger(school.Id, July2027);

        BudgetAggregate next = budget.CopyToNextYear(null, July2027).Value;

        next.Triggers.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            t => t.State.ShouldBe(TriggerState.Expected),
            t => t.ExpectedMonth.ShouldBe(1));
    }

    private static (decimal[] Plan, string[] Payers, decimal[] Shares) Read(BudgetAggregate budget, Line line) =>
    (
        [.. Enumerable.Range(1, 12).Select(m => line.PlannedAmounts.FirstOrDefault(p => p.Month == m)?.Amount.Amount ?? 0m)],
        [.. Enumerable.Range(1, 12).Select(m => string.Join(
            ",",
            line.PayersFor(m, budget.TriggerMonths).OrderBy(p => p.UserId.Value).Select(p => $"{p.UserId.Value}:{p.Percent}")))],
        [.. Enumerable.Range(1, 12).Select(m => line.RentalShareFor(Flat, m, budget.TriggerMonths))]
    );

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static (BudgetAggregate Budget, Line Line, Trigger Trigger) Setup(int triggerMonth)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, AnnaAlone, Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>(),
            Units).Value;
        budget.Commit(5, [new LineAmount(line.Id, Rand(1000))], May2027);
        Trigger trigger = budget.AddTrigger("New school", triggerMonth, May2027).Value;
        budget.AddConditionalChange(line.Id, trigger.Id, 10m, null, May2027);
        budget.AddTriggeredPayers(line.Id, trigger.Id, ThirtySeventy, May2027, Members);
        budget.AddTriggeredRentalShare(line.Id, trigger.Id, Flat, 25m, May2027, Units);
        budget.ClearDomainEvents();
        return (budget, line, trigger);
    }
}
