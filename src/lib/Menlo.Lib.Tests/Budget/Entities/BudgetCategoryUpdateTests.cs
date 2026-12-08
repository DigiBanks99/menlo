using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class BudgetCategoryUpdateTests
{
    [Test]
    public void ACategoryIsRenamed()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, "  House ", move: false, parentId: null);

        ItShouldKeepTheCategory();
        ItShouldTrimTheSpaces();
        ItShouldKeepItsPlace();
        ItShouldAnnounceIt();

        void ItShouldKeepTheCategory() => result.Value.ShouldBeSameAs(home);

        void ItShouldTrimTheSpaces() => home.Name.ShouldBe("House");

        void ItShouldKeepItsPlace() => home.ParentId.ShouldBeNull();

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new CategoryRenamedEvent(budget.Id, home.Id, "House"));
    }

    [Test]
    public void ACategoryIsRenamedToItsOwnNameInAnotherCase()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, "HOME", move: false, parentId: null);

        ItShouldBeRenamed();

        void ItShouldBeRenamed() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            _ => home.Name.ShouldBe("HOME"));
    }

    [Test]
    public void ACategoryIsChangedToWhatItAlreadyIs()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category water = budget.AddCategory("Water", home.Id).Value;
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(water.Id, "Water", move: true, parentId: home.Id);

        ItShouldSucceed();
        ItShouldAnnounceNothing();

        void ItShouldSucceed() => result.IsSuccess.ShouldBeTrue();

        void ItShouldAnnounceNothing() => budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void ACategoryIsChangedWithoutAnyChange()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, name: null, move: false, parentId: null);

        ItShouldKeepEverything();

        void ItShouldKeepEverything() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            _ => home.Name.ShouldBe("Home"),
            _ => budget.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public void ACategoryIsRenamedToABlankName(string name)
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, name, move: false, parentId: null);

        ItShouldBeRefused();
        ItShouldKeepTheName();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidCategoryNameError>().Code.ShouldBe("Budget.InvalidCategoryName");

        void ItShouldKeepTheName() => home.Name.ShouldBe("Home");
    }

    [Test]
    public void ACategoryIsRenamedToANameTooLong()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;

        Result<Category, BudgetError> longest = budget.UpdateCategory(home.Id, new string('a', Category.MaxNameLength), move: false, parentId: null);
        Result<Category, BudgetError> tooLong = budget.UpdateCategory(home.Id, new string('b', Category.MaxNameLength + 1), move: false, parentId: null);

        ItShouldTakeTheLongestName();
        ItShouldRefuseALongerOne();

        void ItShouldTakeTheLongestName() => longest.IsSuccess.ShouldBeTrue();

        void ItShouldRefuseALongerOne() => tooLong.Error.ShouldBeOfType<InvalidCategoryNameError>();
    }

    [Test]
    [Arguments("school")]
    [Arguments(" SCHOOL ")]
    public void ACategoryIsRenamedToASiblingsName(string name)
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.AddCategory("School", parentId: null);
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, name, move: false, parentId: null);

        ItShouldBeRefusedAsTaken();
        ItShouldChangeNothing();

        void ItShouldBeRefusedAsTaken() => result.Error.ShouldBeOfType<CategoryNameTakenError>().ShouldSatisfyAllConditions(
            e => e.Name.ShouldBe(name.Trim()),
            e => e.Code.ShouldBe("Budget.CategoryNameTaken"));

        void ItShouldChangeNothing() => home.ShouldSatisfyAllConditions(
            c => c.Name.ShouldBe("Home"),
            _ => budget.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void ASubcategoryIsRenamedToASiblingsName()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.AddCategory("Water", home.Id);
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(electricity.Id, "water", move: false, parentId: null);

        ItShouldBeRefusedAsTaken();

        void ItShouldBeRefusedAsTaken() => result.Error.ShouldBeOfType<CategoryNameTakenError>();
    }

    [Test]
    public void ASubcategoryIsRenamedToANameUsedElsewhere()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(electricity.Id, "Home", move: false, parentId: null);

        ItShouldBeRenamed();

        void ItShouldBeRenamed() => result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ATopLevelCategoryIsMovedUnderAnother()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(water.Id, name: null, move: true, parentId: home.Id);

        ItShouldKeepTheCategory();
        ItShouldSitUnderTheNewParent();
        ItShouldAnnounceIt();

        void ItShouldKeepTheCategory() => result.Value.ShouldBeSameAs(water);

        void ItShouldSitUnderTheNewParent() => water.ParentId.ShouldBe(home.Id);

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new CategoryMovedEvent(budget.Id, water.Id, home.Id));
    }

    [Test]
    public void ASubcategoryIsMovedUnderAnotherCategory()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category holiday = budget.AddCategory("Holiday", parentId: null).Value;
        Category insurance = budget.AddCategory("Insurance", home.Id).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(insurance.Id, name: null, move: true, parentId: holiday.Id);

        ItShouldSitUnderTheNewParent();

        void ItShouldSitUnderTheNewParent() => result.Value.ParentId.ShouldBe(holiday.Id);
    }

    [Test]
    public void ASubcategoryIsMovedToTheTopLevel()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category water = budget.AddCategory("Water", home.Id).Value;
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(water.Id, name: null, move: true, parentId: null);

        ItShouldBeTopLevel();
        ItShouldAnnounceIt();

        void ItShouldBeTopLevel() => result.Value.IsTopLevel.ShouldBeTrue();

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new CategoryMovedEvent(budget.Id, water.Id, null));
    }

    [Test]
    public void ACategoryWithChildrenIsMovedToTheTopLevel()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.AddCategory("Water", home.Id);

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, name: null, move: true, parentId: null);

        ItShouldSucceed();

        void ItShouldSucceed() => result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ACategoryWithChildrenIsMovedUnderAnother()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category school = budget.AddCategory("School", parentId: null).Value;
        Category water = budget.AddCategory("Water", home.Id).Value;
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, name: "House", move: true, parentId: school.Id);

        ItShouldBeRefused();
        ItShouldChangeNothing();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CategoryHasChildrenError>().ShouldSatisfyAllConditions(
            e => e.CategoryId.ShouldBe(home.Id),
            e => e.Code.ShouldBe("Budget.CategoryHasChildren"));

        void ItShouldChangeNothing() => budget.ShouldSatisfyAllConditions(
            _ => home.ParentId.ShouldBeNull(),
            _ => home.Name.ShouldBe("Home"),
            _ => water.ParentId.ShouldBe(home.Id),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void ACategoryIsMovedUnderOneThatHasLines()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category school = budget.AddCategory("School", parentId: null).Value;
        Category fees = budget.AddCategory("Fees", school.Id).Value;
        AddLineTo(budget, home);
        budget.ClearDomainEvents();

        Result<Category, BudgetError> result = budget.UpdateCategory(fees.Id, name: "Tuition", move: true, parentId: home.Id);

        ItShouldBeRefused();
        ItShouldChangeNothing();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CategoryHasLinesError>().ShouldSatisfyAllConditions(
            e => e.CategoryId.ShouldBe(home.Id),
            e => e.Code.ShouldBe("Budget.CategoryHasLines"));

        void ItShouldChangeNothing() => budget.ShouldSatisfyAllConditions(
            _ => fees.ParentId.ShouldBe(school.Id),
            _ => fees.Name.ShouldBe("Fees"),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void ACategoryIsMovedUnderASubcategory()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category water = budget.AddCategory("Water", home.Id).Value;
        Category school = budget.AddCategory("School", parentId: null).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(school.Id, name: null, move: true, parentId: water.Id);

        ItShouldBeRefusedAsAThirdLevel();
        ItShouldStayWhereItWas();

        void ItShouldBeRefusedAsAThirdLevel() => result.Error.ShouldBeOfType<CategoryTooDeepError>().ParentId.ShouldBe(water.Id);

        void ItShouldStayWhereItWas() => school.ParentId.ShouldBeNull();
    }

    [Test]
    public void ACategoryIsMovedUnderItself()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, name: null, move: true, parentId: home.Id);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CategoryOwnParentError>().Code.ShouldBe("Budget.CategoryOwnParent");
    }

    [Test]
    public void ACategoryIsMovedUnderOneTheBudgetDoesNotHave()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        CategoryId unknown = CategoryId.NewId();

        Result<Category, BudgetError> result = budget.UpdateCategory(home.Id, name: null, move: true, parentId: unknown);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CategoryNotFoundError>().CategoryId.ShouldBe(unknown);
    }

    [Test]
    public void ACategoryIsMovedWhereASiblingHasItsName()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.AddCategory("Insurance", home.Id);
        Category insurance = budget.AddCategory("insurance", parentId: null).Value;

        Result<Category, BudgetError> result = budget.UpdateCategory(insurance.Id, name: null, move: true, parentId: home.Id);

        ItShouldBeRefusedAsTaken();
        ItShouldStayWhereItWas();

        void ItShouldBeRefusedAsTaken() => result.Error.ShouldBeOfType<CategoryNameTakenError>();

        void ItShouldStayWhereItWas() => insurance.ParentId.ShouldBeNull();
    }

    [Test]
    public void ACategoryIsRenamedAndMovedTogether()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        budget.AddCategory("Rates", home.Id);

        Result<Category, BudgetError> taken = budget.UpdateCategory(water.Id, "Rates", move: true, parentId: home.Id);
        Result<Category, BudgetError> result = budget.UpdateCategory(water.Id, "Municipal water", move: true, parentId: home.Id);

        ItShouldRefuseAClashAtTheNewPlace();
        ItShouldChangeBoth();

        void ItShouldRefuseAClashAtTheNewPlace() => taken.Error.ShouldBeOfType<CategoryNameTakenError>();

        void ItShouldChangeBoth() => result.Value.ShouldSatisfyAllConditions(
            c => c.Id.ShouldBe(water.Id),
            c => c.Name.ShouldBe("Municipal water"),
            c => c.ParentId.ShouldBe(home.Id));
    }

    [Test]
    public void ACategoryTheBudgetDoesNotHaveIsChanged()
    {
        BudgetAggregate budget = NewBudget();
        CategoryId unknown = CategoryId.NewId();

        Result<Category, BudgetError> result = budget.UpdateCategory(unknown, "Home", move: false, parentId: null);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CategoryNotFoundError>().CategoryId.ShouldBe(unknown);
    }

    private static void AddLineTo(BudgetAggregate budget, Category category)
    {
        UserId wilma = UserId.NewId();
        budget.AddLine(
            new NewLine(category.Id, "Municipal water", LineDirection.Expense, LineType.Variable, [new Payer(wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { wilma },
            new HashSet<BeneficiaryTagId>());
    }

    private static BudgetAggregate NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        budget.ClearDomainEvents();
        return budget;
    }
}
