using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class BudgetDeleteTests
{
    private const int Year = 2027;

    [Test]
    public void ABudgetWithNoPaymentsAndNoFrozenMonthIsDeleted()
    {
        BudgetAggregate budget = NewBudget();

        UnitResult<BudgetError> result = budget.Delete(hasPayments: false, currentMonth: new DateOnly(Year - 1, 12, 1));

        ItShouldBeDeleted();
        ItShouldAnnounceIt();

        void ItShouldBeDeleted() => result.IsSuccess.ShouldBeTrue();

        void ItShouldAnnounceIt() => budget.DomainEvents
            .ShouldHaveSingleItem()
            .ShouldBe(new BudgetDeletedEvent(budget.Id, Year));
    }

    [Test]
    public void ABudgetIsDeletedInJanuaryOfItsYear()
    {
        BudgetAggregate budget = NewBudget();

        UnitResult<BudgetError> result = budget.Delete(hasPayments: false, currentMonth: new DateOnly(Year, 1, 1));

        result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ABudgetWithAPaymentIsRefused()
    {
        BudgetAggregate budget = NewBudget();

        UnitResult<BudgetError> result = budget.Delete(hasPayments: true, currentMonth: new DateOnly(Year - 1, 12, 1));

        ItShouldRefuseBecauseOfThePayments();
        ItShouldAnnounceNothing();

        void ItShouldRefuseBecauseOfThePayments() => result.Error.ShouldBeOfType<BudgetHasPaymentsError>()
            .Code.ShouldBe("Budget.HasPayments");

        void ItShouldAnnounceNothing() => budget.DomainEvents.ShouldNotContain(e => e is BudgetDeletedEvent);
    }

    [Test]
    public void ABudgetWhoseYearHasStartedIsRefused()
    {
        BudgetAggregate budget = NewBudget();

        UnitResult<BudgetError> result = budget.Delete(hasPayments: false, currentMonth: new DateOnly(Year, 2, 1));

        ItShouldRefuseBecauseTheYearStarted();
        ItShouldAnnounceNothing();

        void ItShouldRefuseBecauseTheYearStarted() => result.Error.ShouldBeOfType<BudgetYearStartedError>()
            .Code.ShouldBe("Budget.YearStarted");

        void ItShouldAnnounceNothing() => budget.DomainEvents.ShouldNotContain(e => e is BudgetDeletedEvent);
    }

    private static BudgetAggregate NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(Year).Value;
        budget.ClearDomainEvents();
        return budget;
    }
}
