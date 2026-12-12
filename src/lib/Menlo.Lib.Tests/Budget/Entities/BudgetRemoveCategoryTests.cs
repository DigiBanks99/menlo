using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class BudgetRemoveCategoryTests
{
    [Test]
    public void AnEmptyTopLevelCategoryIsRemoved()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category school = budget.AddCategory("School", parentId: null).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveCategory(home.Id, hasUnsortedSplits: false);

        ItShouldBeRemoved();
        ItShouldKeepTheOthers();
        ItShouldAnnounceIt();

        void ItShouldBeRemoved() => result.IsSuccess.ShouldBeTrue();

        void ItShouldKeepTheOthers() => budget.Categories.ShouldBe([school]);

        void ItShouldAnnounceIt() => budget.DomainEvents
            .ShouldHaveSingleItem()
            .ShouldBe(new CategoryRemovedEvent(budget.Id, home.Id));
    }

    [Test]
    public void ASubcategoryIsRemoved()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;

        UnitResult<BudgetError> result = budget.RemoveCategory(electricity.Id, hasUnsortedSplits: false);

        ItShouldBeRemoved();
        ItShouldLeaveItsParent();

        void ItShouldBeRemoved() => result.IsSuccess.ShouldBeTrue();

        void ItShouldLeaveItsParent() => budget.Categories.ShouldBe([home]);
    }

    [Test]
    public void ACategoryWithSubcategoriesIsNotRemoved()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveCategory(home.Id, hasUnsortedSplits: false);

        ItShouldBeRefusedAsNotEmpty();
        ItShouldLeaveTheTreeAsItWas();
        ItShouldAnnounceNothing();

        void ItShouldBeRefusedAsNotEmpty() => result.Error.ShouldBeOfType<CategoryNotEmptyError>().ShouldSatisfyAllConditions(
            e => e.CategoryId.ShouldBe(home.Id),
            e => e.Code.ShouldBe("Budget.CategoryNotEmpty"));

        void ItShouldLeaveTheTreeAsItWas() => budget.Categories.ShouldBe([home, electricity]);

        void ItShouldAnnounceNothing() => budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ACategoryIsRemovedOnceItsSubcategoriesAre()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;
        budget.RemoveCategory(electricity.Id, hasUnsortedSplits: false);

        UnitResult<BudgetError> result = budget.RemoveCategory(home.Id, hasUnsortedSplits: false);

        ItShouldBeRemoved();

        void ItShouldBeRemoved() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            _ => budget.Categories.ShouldBeEmpty());
    }

    [Test]
    public void ACategoryWithLinesIsNotRemoved()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;
        UserId wilma = UserId.NewId();
        budget.AddLine(
            new NewLine(water.Id, "Municipal water", LineDirection.Expense, LineType.Variable, [new Payer(wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { wilma },
            new HashSet<BeneficiaryTagId>());
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveCategory(water.Id, hasUnsortedSplits: false);

        ItShouldBeRefusedAsNotEmpty();
        ItShouldLeaveTheCategoryAndItsLine();
        ItShouldAnnounceNothing();

        void ItShouldBeRefusedAsNotEmpty() => result.Error.ShouldBeOfType<CategoryNotEmptyError>().CategoryId.ShouldBe(water.Id);

        void ItShouldLeaveTheCategoryAndItsLine() => budget.ShouldSatisfyAllConditions(
            b => b.Categories.ShouldBe([water]),
            b => b.Lines.Count.ShouldBe(1));

        void ItShouldAnnounceNothing() => budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ACategoryWithUnsortedSplitsIsNotRemoved()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveCategory(water.Id, hasUnsortedSplits: true);

        ItShouldBeRefusedForItsUnsortedSplits();
        ItShouldLeaveTheCategory();
        ItShouldAnnounceNothing();

        void ItShouldBeRefusedForItsUnsortedSplits() => result.Error.ShouldBeOfType<CategoryHasUnsortedSplitsError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.CategoryHasUnsortedSplits"),
            e => e.CategoryId.ShouldBe(water.Id));

        void ItShouldLeaveTheCategory() => budget.Categories.ShouldBe([water]);

        void ItShouldAnnounceNothing() => budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ACategoryTheBudgetDoesNotHaveIsRemoved()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        CategoryId unknown = CategoryId.NewId();

        UnitResult<BudgetError> result = budget.RemoveCategory(unknown, hasUnsortedSplits: false);

        ItShouldBeRefusedAsUnknown();
        ItShouldLeaveTheTreeAsItWas();

        void ItShouldBeRefusedAsUnknown() => result.Error.ShouldBeOfType<CategoryNotFoundError>().CategoryId.ShouldBe(unknown);

        void ItShouldLeaveTheTreeAsItWas() => budget.Categories.ShouldBe([home]);
    }

    [Test]
    public void ARemovedCategorysNameIsAddedAgain()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.RemoveCategory(home.Id, hasUnsortedSplits: false);

        Result<Category, BudgetError> result = budget.AddCategory("Home", parentId: null);

        ItShouldBeAdded();

        void ItShouldBeAdded() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => r.Value.Id.ShouldNotBe(home.Id));
    }

    private static BudgetAggregate NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        budget.ClearDomainEvents();
        return budget;
    }
}
