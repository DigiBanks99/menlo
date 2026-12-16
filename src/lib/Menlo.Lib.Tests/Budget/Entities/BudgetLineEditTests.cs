using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class BudgetLineEditTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();

    [Test]
    public void ALinesDetailsAreEdited()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();
        BeneficiaryTagId tag = BeneficiaryTagId.NewId();
        budget.ClearDomainEvents();

        Result<Line, BudgetError> result = budget.EditLine(
            line.Id,
            new LineChanges(
                Name: "  Water and sewage ",
                LineType: LineType.Provision,
                Payers: [new Payer(Wilma, 70), new Payer(Pieter, 30)],
                Beneficiary: Beneficiary.ForTag(tag),
                CanBeCut: true),
            Members(Wilma, Pieter),
            new HashSet<BeneficiaryTagId> { tag });

        ItShouldChangeWhatWasGiven();
        ItShouldKeepTheDirection();
        ItShouldAnnounceIt();

        void ItShouldChangeWhatWasGiven() => result.Value.ShouldSatisfyAllConditions(
            l => l.ShouldBeSameAs(line),
            l => l.Name.ShouldBe("Water and sewage"),
            l => l.LineType.ShouldBe(LineType.Provision),
            l => l.Payers.ShouldBe([new Payer(Wilma, 70), new Payer(Pieter, 30)]),
            l => l.Beneficiary.ShouldBe(Beneficiary.ForTag(tag)),
            l => l.CanBeCut.ShouldBeTrue());

        void ItShouldKeepTheDirection() => line.Direction.ShouldBe(LineDirection.Expense);

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new LineEditedEvent(budget.Id, line.Id, line.CategoryId, "Water and sewage", Moved: false));
    }

    [Test]
    public void ALineIsEditedWithNothingGiven()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();

        Result<Line, BudgetError> result = budget.EditLine(line.Id, new LineChanges(), Members(), NoTags);

        ItShouldLeaveTheLineAsItWas();

        void ItShouldLeaveTheLineAsItWas() => result.Value.ShouldSatisfyAllConditions(
            l => l.Name.ShouldBe("Water"),
            l => l.LineType.ShouldBe(LineType.Variable),
            l => l.Payers.ShouldBe([new Payer(Wilma, 100)]),
            l => l.Beneficiary.ShouldBe(Beneficiary.Household),
            l => l.CanBeCut.ShouldBeFalse());
    }

    [Test]
    public void ALineMovesToAnotherLowestLevelCategory()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;
        budget.ClearDomainEvents();

        Result<Line, BudgetError> result = budget.EditLine(
            line.Id, new LineChanges(CategoryId: electricity.Id), Members(), NoTags);

        ItShouldMoveTheLine();
        ItShouldKeepItsIdentity();
        ItShouldAnnounceTheMove();

        void ItShouldMoveTheLine() => result.Value.CategoryId.ShouldBe(electricity.Id);

        void ItShouldKeepItsIdentity() => budget.Lines.ShouldHaveSingleItem().Id.ShouldBe(line.Id);

        void ItShouldAnnounceTheMove() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new LineEditedEvent(budget.Id, line.Id, electricity.Id, "Water", Moved: true));
    }

    [Test]
    public void ALineIsMovedToACategoryThatCannotHoldIt()
    {
        (BudgetAggregate budget, Line line, Category water) = BudgetWithLine();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.AddCategory("Electricity", home.Id);
        BudgetAggregate other = BudgetAggregate.Create(2027).Value;
        Category elsewhere = other.AddCategory("Water", parentId: null).Value;

        Result<Line, BudgetError> upTheTree = budget.EditLine(line.Id, new LineChanges(CategoryId: home.Id), Members(), NoTags);
        Result<Line, BudgetError> unknown = budget.EditLine(line.Id, new LineChanges(CategoryId: elsewhere.Id), Members(), NoTags);

        ItShouldRefuseACategoryWithSubcategories();
        ItShouldRefuseACategoryTheBudgetDoesNotHave();
        ItShouldLeaveTheLineWhereItWas();

        void ItShouldRefuseACategoryWithSubcategories() => upTheTree.Error.ShouldBeOfType<CategoryNotLowestLevelError>();

        void ItShouldRefuseACategoryTheBudgetDoesNotHave() => unknown.Error.ShouldBeOfType<CategoryNotFoundError>();

        void ItShouldLeaveTheLineWhereItWas() => line.CategoryId.ShouldBe(water.Id);
    }

    [Test]
    public void ALineIsEditedWithSomethingWrong()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();
        UserId stranger = UserId.NewId();
        BeneficiaryTagId missingTag = BeneficiaryTagId.NewId();

        Result<Line, BudgetError> blank = budget.EditLine(line.Id, new LineChanges(Name: "  "), Members(), NoTags);
        Result<Line, BudgetError> tooLong = budget.EditLine(line.Id, new LineChanges(Name: new string('x', 101)), Members(), NoTags);
        Result<Line, BudgetError> badType = budget.EditLine(line.Id, new LineChanges(LineType: (LineType)99), Members(), NoTags);
        Result<Line, BudgetError> badPayers = budget.EditLine(
            line.Id, new LineChanges(Payers: [new Payer(Wilma, 60)]), Members(Wilma), NoTags);
        Result<Line, BudgetError> payerNotAMember = budget.EditLine(
            line.Id, new LineChanges(Payers: [new Payer(stranger, 100)]), Members(Wilma), NoTags);
        Result<Line, BudgetError> memberNotAMember = budget.EditLine(
            line.Id, new LineChanges(Beneficiary: Beneficiary.ForMember(stranger)), Members(Wilma), NoTags);
        Result<Line, BudgetError> tagMissing = budget.EditLine(
            line.Id, new LineChanges(Beneficiary: Beneficiary.ForTag(missingTag)), Members(Wilma), NoTags);

        ItShouldRefuseEach();
        ItShouldChangeNothing();

        void ItShouldRefuseEach()
        {
            blank.Error.ShouldBeOfType<InvalidLineNameError>();
            tooLong.Error.ShouldBeOfType<InvalidLineNameError>();
            badType.Error.ShouldBeOfType<InvalidLineTypeError>();
            badPayers.Error.ShouldBeOfType<InvalidPayersError>();
            payerNotAMember.Error.ShouldBeOfType<PayerNotAMemberError>();
            memberNotAMember.Error.ShouldBeOfType<BeneficiaryNotAMemberError>();
            tagMissing.Error.ShouldBeOfType<BeneficiaryTagNotFoundError>();
        }

        void ItShouldChangeNothing() => line.ShouldSatisfyAllConditions(
            l => l.Name.ShouldBe("Water"),
            l => l.Payers.ShouldBe([new Payer(Wilma, 100)]),
            l => l.Beneficiary.ShouldBe(Beneficiary.Household));
    }

    [Test]
    public void ALineThatTheBudgetDoesNotHaveIsChanged()
    {
        (BudgetAggregate budget, _, _) = BudgetWithLine();
        LineId unknown = LineId.NewId();

        Result<Line, BudgetError> edited = budget.EditLine(unknown, new LineChanges(Name: "Rates"), Members(), NoTags);
        UnitResult<BudgetError> removed = budget.RemoveLine(unknown, hasPayments: false, hasFrozenPlannedAmount: false);

        ItShouldRefuseTheEdit();
        ItShouldRefuseTheRemoval();

        void ItShouldRefuseTheEdit() => edited.Error.ShouldBeOfType<LineNotFoundError>().Code.ShouldBe("Budget.LineNotFound");

        void ItShouldRefuseTheRemoval() => removed.Error.ShouldBeOfType<LineNotFoundError>();
    }

    [Test]
    public void ALineIsRemoved()
    {
        (BudgetAggregate budget, Line line, Category water) = BudgetWithLine();
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveLine(line.Id, hasPayments: false, hasFrozenPlannedAmount: false);

        ItShouldBeRemoved();
        ItShouldAnnounceIt();

        void ItShouldBeRemoved()
        {
            result.IsSuccess.ShouldBeTrue();
            budget.Lines.ShouldBeEmpty();
        }

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new LineRemovedEvent(budget.Id, line.Id, water.Id, "Water"));
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public void ALineInUseIsRemoved(bool hasPayments, bool hasFrozenPlannedAmount)
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveLine(line.Id, hasPayments, hasFrozenPlannedAmount);

        ItShouldBeRefused();
        ItShouldKeepTheLine();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<LineInUseError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.LineInUse"),
            e => e.LineId.ShouldBe(line.Id));

        void ItShouldKeepTheLine()
        {
            budget.Lines.ShouldHaveSingleItem();
            budget.DomainEvents.ShouldBeEmpty();
        }
    }

    [Test]
    public void ALineWithPaymentsIsPutInAPayslip()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        budget.ClearDomainEvents();

        Result<Line, BudgetError> result = budget.EditLine(
            line.Id, new LineChanges(PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning), Members(Wilma), NoTags, hasPayments: true);

        ItShouldBeRefused();
        ItShouldLeaveTheLineAsItWas();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PayslipLineHasPaymentsError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.PayslipLineHasPayments"),
            e => e.LineId.ShouldBe(line.Id));

        void ItShouldLeaveTheLineAsItWas() => line.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBeNull(),
            l => l.PayslipKind.ShouldBeNull(),
            l => l.TakesPayments.ShouldBeTrue(),
            _ => budget.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void ALineWithPaymentsIsEditedWithoutAPayslip()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();

        Result<Line, BudgetError> result = budget.EditLine(
            line.Id, new LineChanges(Name: "Water"), Members(Wilma), NoTags, hasPayments: true);

        result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ALineForARentalUnitIsPutInAPayslip()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category recovery = budget.AddCategory("Recovery", parentId: null).Value;
        RentalUnitId cottage = RentalUnitId.NewId();
        Line line = budget.AddLine(
            new NewLine(
                recovery.Id, "Utility recovery", LineDirection.Income, LineType.Variable, [new Payer(Wilma, 100)], Beneficiary.Household,
                RentalUnitId: cottage, TakesPayments: false),
            Members(Wilma),
            NoTags,
            new HashSet<RentalUnitId> { cottage }).Value;
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        budget.ClearDomainEvents();

        Result<Line, BudgetError> result = budget.EditLine(
            line.Id, new LineChanges(PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning), Members(Wilma), NoTags);

        ItShouldBeRefused();
        ItShouldLeaveTheLineAsItWas();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PayslipLineHasRentalUnitError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.PayslipLineHasRentalUnit"),
            e => e.LineId.ShouldBe(line.Id));

        void ItShouldLeaveTheLineAsItWas() => line.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBeNull(),
            l => l.PayslipKind.ShouldBeNull(),
            l => l.RentalUnitId.ShouldBe(cottage),
            _ => budget.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void APayslipLineIsPutInAnotherPayslip()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();
        Payslip main = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        Payslip side = budget.AddPayslip("Side job", Wilma, Members(Wilma)).Value;
        budget.EditLine(line.Id, new LineChanges(PayslipId: main.Id, PayslipKind: PayslipKind.Earning), Members(Wilma), NoTags);
        budget.ClearDomainEvents();

        Result<Line, BudgetError> result = budget.EditLine(
            line.Id, new LineChanges(PayslipId: side.Id, PayslipKind: PayslipKind.Tax), Members(Wilma), NoTags);

        ItShouldBeRefused();
        ItShouldLeaveTheLineAsItWas();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PayslipLineCannotMoveError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.PayslipLineCannotMove"),
            e => e.Message.ShouldContain("Remove the line and add it again"),
            e => e.LineId.ShouldBe(line.Id));

        void ItShouldLeaveTheLineAsItWas() => line.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBe(main.Id),
            l => l.PayslipKind.ShouldBe(PayslipKind.Earning),
            _ => budget.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void APayslipLineIsEditedInItsOwnPayslipOrWithoutOne()
    {
        (BudgetAggregate budget, Line line, _) = BudgetWithLine();
        Payslip main = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        budget.EditLine(line.Id, new LineChanges(PayslipId: main.Id, PayslipKind: PayslipKind.Earning), Members(Wilma), NoTags);

        Result<Line, BudgetError> samePayslip = budget.EditLine(
            line.Id, new LineChanges(PayslipId: main.Id, PayslipKind: PayslipKind.Tax), Members(Wilma), NoTags);
        Result<Line, BudgetError> noPayslip = budget.EditLine(line.Id, new LineChanges(Name: "Salary"), Members(Wilma), NoTags);

        samePayslip.IsSuccess.ShouldBeTrue();
        noPayslip.IsSuccess.ShouldBeTrue();
        line.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBe(main.Id),
            l => l.PayslipKind.ShouldBe(PayslipKind.Tax),
            l => l.Name.ShouldBe("Salary"));
    }

    private static IReadOnlySet<BeneficiaryTagId> NoTags { get; } = new HashSet<BeneficiaryTagId>();

    private static IReadOnlySet<UserId> Members(params UserId[] members) => members.ToHashSet();

    private static (BudgetAggregate Budget, Line Line, Category Category) BudgetWithLine()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(water.Id, "Water", LineDirection.Expense, LineType.Variable, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members(Wilma),
            NoTags).Value;
        budget.ClearDomainEvents();
        return (budget, line, water);
    }
}
