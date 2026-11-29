using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class BudgetLineTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();

    [Test]
    public void ALineIsAddedToALowestLevelCategory()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;
        budget.ClearDomainEvents();

        Result<Line, BudgetError> result = budget.AddLine(
            Valid(water.Id) with
            {
                Name = "  Municipal water ",
                Direction = LineDirection.Expense,
                LineType = LineType.Variable,
                Payers = [new Payer(Wilma, 60), new Payer(Pieter, 40)],
                Beneficiary = Beneficiary.Household,
                CanBeCut = true
            },
            Members(Wilma, Pieter),
            NoTags);

        ItShouldBeAdded();
        ItShouldKeepWhatWasGiven();
        ItShouldKeepThePayersShares();
        ItShouldAnnounceIt();

        void ItShouldBeAdded() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => r.Value.Id.Value.ShouldNotBe(Guid.Empty),
            r => r.Value.BudgetId.ShouldBe(budget.Id),
            r => budget.Lines.ShouldHaveSingleItem().ShouldBeSameAs(r.Value));

        void ItShouldKeepWhatWasGiven() => result.Value.ShouldSatisfyAllConditions(
            l => l.CategoryId.ShouldBe(water.Id),
            l => l.Name.ShouldBe("Municipal water"),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.LineType.ShouldBe(LineType.Variable),
            l => l.CanBeCut.ShouldBeTrue(),
            l => l.Beneficiary.Kind.ShouldBe(BeneficiaryKind.Household));

        void ItShouldKeepThePayersShares() => result.Value.Payers
            .ShouldBe([new Payer(Wilma, 60), new Payer(Pieter, 40)]);

        void ItShouldAnnounceIt() => budget.DomainEvents
            .ShouldHaveSingleItem()
            .ShouldBe(new LineAddedEvent(budget.Id, result.Value.Id, water.Id, "Municipal water"));
    }

    [Test]
    public void ALineCanBeCutOnlyWhenAskedFor()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Line line = budget.AddLine(Valid(water.Id), Members(Wilma), NoTags).Value;

        ItShouldNotBeCuttable();

        void ItShouldNotBeCuttable() => line.CanBeCut.ShouldBeFalse();
    }

    [Test]
    public void ALineIsAddedToASubcategory()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;

        Result<Line, BudgetError> result = budget.AddLine(Valid(electricity.Id), Members(Wilma), NoTags);

        ItShouldBeAdded();

        void ItShouldBeAdded() => result.Value.CategoryId.ShouldBe(electricity.Id);
    }

    [Test]
    public void ALineIsAddedToACategoryThatHasSubcategories()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.AddCategory("Electricity", home.Id);

        Result<Line, BudgetError> result = budget.AddLine(Valid(home.Id), Members(Wilma), NoTags);

        ItShouldBeRefused();
        ItShouldAddNothing();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CategoryNotLowestLevelError>().ShouldSatisfyAllConditions(
            e => e.CategoryId.ShouldBe(home.Id),
            e => e.Code.ShouldBe("Budget.CategoryNotLowestLevel"));

        void ItShouldAddNothing() => budget.Lines.ShouldBeEmpty();
    }

    [Test]
    public void ALineIsAddedToACategoryTheBudgetDoesNotHave()
    {
        BudgetAggregate budget = NewBudget();
        BudgetAggregate other = NewBudget();
        Category elsewhere = other.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> unknown = budget.AddLine(Valid(CategoryId.NewId()), Members(Wilma), NoTags);
        Result<Line, BudgetError> fromAnotherBudget = budget.AddLine(Valid(elsewhere.Id), Members(Wilma), NoTags);

        ItShouldRefuseAnUnknownCategory();
        ItShouldRefuseAnotherBudgetsCategory();

        void ItShouldRefuseAnUnknownCategory() => unknown.Error.ShouldBeOfType<CategoryNotFoundError>();

        void ItShouldRefuseAnotherBudgetsCategory() => fromAnotherBudget.Error.ShouldBeOfType<CategoryNotFoundError>();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public void ALineIsAddedWithoutAName(string? name)
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> result = budget.AddLine(Valid(water.Id) with { Name = name }, Members(Wilma), NoTags);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidLineNameError>().Code.ShouldBe("Budget.InvalidLineName");
    }

    [Test]
    public void ALineIsAddedWithANameAtAndOverTheLimit()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> atTheLimit = budget.AddLine(
            Valid(water.Id) with { Name = new string('a', Line.MaxNameLength) }, Members(Wilma), NoTags);
        Result<Line, BudgetError> overTheLimit = budget.AddLine(
            Valid(water.Id) with { Name = new string('a', Line.MaxNameLength + 1) }, Members(Wilma), NoTags);

        ItShouldAllowTheLimit();
        ItShouldRefuseOverTheLimit();

        void ItShouldAllowTheLimit() => atTheLimit.IsSuccess.ShouldBeTrue();

        void ItShouldRefuseOverTheLimit() => overTheLimit.Error.ShouldBeOfType<InvalidLineNameError>();
    }

    [Test]
    public void ALineIsAddedWithTheSameNameAsAnother()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;
        budget.AddLine(Valid(water.Id) with { Name = "Municipal" }, Members(Wilma), NoTags);

        Result<Line, BudgetError> result = budget.AddLine(Valid(water.Id) with { Name = "municipal" }, Members(Wilma), NoTags);

        ItShouldBeAdded();

        void ItShouldBeAdded() => result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    [Arguments(0)]
    [Arguments(3)]
    public void ALineIsAddedWithADirectionThatIsNeitherIncomeNorExpense(int direction)
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> result = budget.AddLine(
            Valid(water.Id) with { Direction = (LineDirection)direction }, Members(Wilma), NoTags);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidLineDirectionError>();
    }

    [Test]
    [Arguments(0)]
    [Arguments(5)]
    public void ALineIsAddedWithALineTypeThatIsNotOneOfTheFour(int lineType)
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> result = budget.AddLine(
            Valid(water.Id) with { LineType = (LineType)lineType }, Members(Wilma), NoTags);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidLineTypeError>();
    }

    [Test]
    public void ALineIsAddedWithADirectionAndLineTypeNobodyChose()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> noDirection = budget.AddLine(Valid(water.Id) with { Direction = null }, Members(Wilma), NoTags);
        Result<Line, BudgetError> noType = budget.AddLine(Valid(water.Id) with { LineType = null }, Members(Wilma), NoTags);

        ItShouldRefuseAMissingDirection();
        ItShouldRefuseAMissingLineType();

        void ItShouldRefuseAMissingDirection() => noDirection.Error.ShouldBeOfType<InvalidLineDirectionError>()
            .Code.ShouldBe("Budget.InvalidLineDirection");

        void ItShouldRefuseAMissingLineType() => noType.Error.ShouldBeOfType<InvalidLineTypeError>()
            .Code.ShouldBe("Budget.InvalidLineType");
    }

    [Test]
    public void ALineIsAddedForEachDirectionAndLineType()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        List<Line> lines = [];
        foreach (LineDirection direction in Enum.GetValues<LineDirection>())
        {
            foreach (LineType lineType in Enum.GetValues<LineType>())
            {
                lines.Add(budget.AddLine(
                    Valid(water.Id) with { Direction = direction, LineType = lineType }, Members(Wilma), NoTags).Value);
            }
        }

        ItShouldAddOneOfEach();

        void ItShouldAddOneOfEach() => lines.Select(l => (l.Direction, l.LineType)).Distinct().Count().ShouldBe(8);
    }

    [Test]
    public void ALineIsAddedWithPayersThatAddToOneHundred()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> alone = budget.AddLine(
            Valid(water.Id) with { Payers = [new Payer(Wilma, 100)] }, Members(Wilma), NoTags);
        Result<Line, BudgetError> shared = budget.AddLine(
            Valid(water.Id) with { Payers = [new Payer(Wilma, 1), new Payer(Pieter, 99)] }, Members(Wilma, Pieter), NoTags);

        ItShouldAllowOnePayerForTheWholeLine();
        ItShouldAllowASplit();

        void ItShouldAllowOnePayerForTheWholeLine() => alone.IsSuccess.ShouldBeTrue();

        void ItShouldAllowASplit() => shared.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ALineIsAddedWithPayersThatDoNotAddToOneHundred()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> under = budget.AddLine(
            Valid(water.Id) with { Payers = [new Payer(Wilma, 60), new Payer(Pieter, 30)] }, Members(Wilma, Pieter), NoTags);
        Result<Line, BudgetError> over = budget.AddLine(
            Valid(water.Id) with { Payers = [new Payer(Wilma, 60), new Payer(Pieter, 50)] }, Members(Wilma, Pieter), NoTags);

        ItShouldRefuseSharesUnderOneHundred();
        ItShouldRefuseSharesOverOneHundred();
        ItShouldAddNothing();

        void ItShouldRefuseSharesUnderOneHundred() => under.Error.ShouldBeOfType<InvalidPayersError>()
            .Code.ShouldBe("Budget.InvalidPayers");

        void ItShouldRefuseSharesOverOneHundred() => over.Error.ShouldBeOfType<InvalidPayersError>();

        void ItShouldAddNothing() => budget.Lines.ShouldBeEmpty();
    }

    [Test]
    public void ALineIsAddedWithoutPayers()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> result = budget.AddLine(Valid(water.Id) with { Payers = [] }, Members(Wilma), NoTags);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidPayersError>();
    }

    [Test]
    public void ALineIsAddedWithTheSamePayerTwice()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> result = budget.AddLine(
            Valid(water.Id) with { Payers = [new Payer(Wilma, 50), new Payer(Wilma, 50)] }, Members(Wilma), NoTags);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidPayersError>();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-10)]
    [Arguments(101)]
    public void ALineIsAddedWithAShareOutsideOneToOneHundred(int percent)
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        // The other payer makes the shares add to 100, so only the share's own range is wrong
        Result<Line, BudgetError> result = budget.AddLine(
            Valid(water.Id) with { Payers = [new Payer(Wilma, percent), new Payer(Pieter, 100 - percent)] },
            Members(Wilma, Pieter),
            NoTags);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidPayersError>();
    }

    [Test]
    public void ALineIsAddedWithAPayerWhoHasNotSignedIn()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;
        UserId stranger = UserId.NewId();

        Result<Line, BudgetError> result = budget.AddLine(
            Valid(water.Id) with { Payers = [new Payer(Wilma, 50), new Payer(stranger, 50)] }, Members(Wilma), NoTags);

        ItShouldBeRefused();
        ItShouldAddNothing();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PayerNotAMemberError>().ShouldSatisfyAllConditions(
            e => e.UserId.ShouldBe(stranger),
            e => e.Code.ShouldBe("Budget.PayerNotAMember"));

        void ItShouldAddNothing() => budget.Lines.ShouldBeEmpty();
    }

    [Test]
    public void ALineIsAddedForAMember()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> signedIn = budget.AddLine(
            Valid(water.Id) with { Beneficiary = Beneficiary.ForMember(Pieter) }, Members(Wilma, Pieter), NoTags);
        Result<Line, BudgetError> stranger = budget.AddLine(
            Valid(water.Id) with { Beneficiary = Beneficiary.ForMember(Pieter) }, Members(Wilma), NoTags);

        ItShouldBeForTheMember();
        ItShouldRefuseAMemberWhoHasNotSignedIn();

        void ItShouldBeForTheMember() => signedIn.Value.Beneficiary.ShouldSatisfyAllConditions(
            b => b.Kind.ShouldBe(BeneficiaryKind.Member),
            b => b.MemberId.ShouldBe(Pieter),
            b => b.TagId.ShouldBeNull());

        void ItShouldRefuseAMemberWhoHasNotSignedIn() => stranger.Error.ShouldBeOfType<BeneficiaryNotAMemberError>()
            .Code.ShouldBe("Budget.BeneficiaryNotAMember");
    }

    [Test]
    public void ALineIsAddedForATag()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;
        BeneficiaryTagId tag = BeneficiaryTagId.NewId();

        Result<Line, BudgetError> known = budget.AddLine(
            Valid(water.Id) with { Beneficiary = Beneficiary.ForTag(tag) }, Members(Wilma), new HashSet<BeneficiaryTagId> { tag });
        Result<Line, BudgetError> unknown = budget.AddLine(
            Valid(water.Id) with { Beneficiary = Beneficiary.ForTag(tag) }, Members(Wilma), NoTags);

        ItShouldBeForTheTag();
        ItShouldRefuseATagThatDoesNotExist();

        void ItShouldBeForTheTag() => known.Value.Beneficiary.ShouldSatisfyAllConditions(
            b => b.Kind.ShouldBe(BeneficiaryKind.Tag),
            b => b.TagId.ShouldBe(tag),
            b => b.MemberId.ShouldBeNull());

        void ItShouldRefuseATagThatDoesNotExist() => unknown.Error.ShouldBeOfType<BeneficiaryTagNotFoundError>().ShouldSatisfyAllConditions(
            e => e.TagId.ShouldBe(tag),
            e => e.Code.ShouldBe("Budget.BeneficiaryTagNotFound"));
    }

    [Test]
    public void AnIncomeLineIsUtilityRecoveryForARentalUnit()
    {
        BudgetAggregate budget = NewBudget();
        Category recovery = budget.AddCategory("Recovery", parentId: null).Value;
        RentalUnitId unit = RentalUnitId.NewId();

        Result<Line, BudgetError> result = budget.AddLine(
            Valid(recovery.Id) with { Name = "Utility recovery", Direction = LineDirection.Income, RentalUnitId = unit },
            Members(Wilma),
            NoTags,
            new HashSet<RentalUnitId> { unit });
        Result<Line, BudgetError> plain = budget.AddLine(
            Valid(recovery.Id) with { Direction = LineDirection.Income }, Members(Wilma), NoTags);

        ItShouldBeTiedToTheUnit();
        ItShouldLeaveOtherLinesWithoutAUnit();

        void ItShouldBeTiedToTheUnit() => result.Value.RentalUnitId.ShouldBe(unit);

        void ItShouldLeaveOtherLinesWithoutAUnit() => plain.Value.RentalUnitId.ShouldBeNull();
    }

    [Test]
    public void AnExpenseLineCannotBeUtilityRecovery()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;
        RentalUnitId unit = RentalUnitId.NewId();

        Result<Line, BudgetError> result = budget.AddLine(
            Valid(water.Id) with { RentalUnitId = unit },
            Members(Wilma),
            NoTags,
            new HashSet<RentalUnitId> { unit });

        ItShouldBeRefused();
        ItShouldAddNothing();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<UtilityRecoveryNotIncomeError>().ShouldSatisfyAllConditions(
            e => e.RentalUnitId.ShouldBe(unit),
            e => e.Code.ShouldBe("Budget.UtilityRecoveryNotIncome"));

        void ItShouldAddNothing() => budget.Lines.ShouldBeEmpty();
    }

    [Test]
    public void AnIncomeLineCannotBeUtilityRecoveryForAUnitThatDoesNotExist()
    {
        BudgetAggregate budget = NewBudget();
        Category recovery = budget.AddCategory("Recovery", parentId: null).Value;
        RentalUnitId unit = RentalUnitId.NewId();

        Result<Line, BudgetError> unknown = budget.AddLine(
            Valid(recovery.Id) with { Direction = LineDirection.Income, RentalUnitId = unit }, Members(Wilma), NoTags);

        ItShouldBeRefused();

        void ItShouldBeRefused() => unknown.Error.ShouldBeOfType<RentalUnitNotFoundError>().ShouldSatisfyAllConditions(
            e => e.RentalUnitId.ShouldBe(unit),
            e => e.Code.ShouldBe("RentalUnit.NotFound"));
    }

    [Test]
    public void ABeneficiaryIsChosen()
    {
        BeneficiaryTagId tag = BeneficiaryTagId.NewId();

        Result<Beneficiary, BudgetError> member = Beneficiary.Choose(Wilma, null, household: false);
        Result<Beneficiary, BudgetError> tagged = Beneficiary.Choose(null, tag, household: false);
        Result<Beneficiary, BudgetError> household = Beneficiary.Choose(null, null, household: true);
        Result<Beneficiary, BudgetError> nobody = Beneficiary.Choose(null, null, household: false);
        Result<Beneficiary, BudgetError> two = Beneficiary.Choose(Wilma, tag, household: false);
        Result<Beneficiary, BudgetError> three = Beneficiary.Choose(Wilma, tag, household: true);

        ItShouldChooseOne();
        ItShouldRefuseNoneOrMoreThanOne();

        void ItShouldChooseOne()
        {
            member.Value.ShouldBe(Beneficiary.ForMember(Wilma));
            tagged.Value.ShouldBe(Beneficiary.ForTag(tag));
            household.Value.ShouldBe(Beneficiary.Household);
        }

        void ItShouldRefuseNoneOrMoreThanOne()
        {
            nobody.Error.ShouldBeOfType<InvalidBeneficiaryError>().Code.ShouldBe("Budget.InvalidBeneficiary");
            two.Error.ShouldBeOfType<InvalidBeneficiaryError>();
            three.Error.ShouldBeOfType<InvalidBeneficiaryError>();
        }
    }

    private static IReadOnlySet<BeneficiaryTagId> NoTags { get; } = new HashSet<BeneficiaryTagId>();

    private static IReadOnlySet<UserId> Members(params UserId[] members) => members.ToHashSet();

    private static NewLine Valid(CategoryId categoryId) => new(
        categoryId,
        "Municipal water",
        LineDirection.Expense,
        LineType.Variable,
        [new Payer(Wilma, 100)],
        Beneficiary.Household);

    private static BudgetAggregate NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        budget.ClearDomainEvents();
        return budget;
    }
}
