using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class BudgetPayslipTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();

    [Test]
    public void APayslipIsAddedWithItsNetPayLine()
    {
        BudgetAggregate budget = NewBudget();

        Result<Payslip, BudgetError> result = budget.AddPayslip("  Main job ", Wilma, Members(Wilma));

        ItShouldBeAdded();
        ItShouldBelongToTheMember();
        ItShouldMakeItsNetPayAnIncomeLineForThem();
        ItShouldPutTheNetPayInThePayslipsCategory();
        ItShouldAnnounceIt();

        void ItShouldBeAdded() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => r.Value.Name.ShouldBe("Main job"),
            r => r.Value.BudgetId.ShouldBe(budget.Id),
            r => budget.Payslips.ShouldHaveSingleItem().ShouldBeSameAs(r.Value));

        void ItShouldBelongToTheMember() => result.Value.OwnerId.ShouldBe(Wilma);

        void ItShouldMakeItsNetPayAnIncomeLineForThem()
        {
            Line netPay = budget.Lines.ShouldHaveSingleItem();
            netPay.ShouldSatisfyAllConditions(
                l => l.Id.ShouldBe(result.Value.NetPayLineId),
                l => l.Name.ShouldBe("Main job net pay"),
                l => l.Direction.ShouldBe(LineDirection.Income),
                l => l.LineType.ShouldBe(LineType.Variable),
                l => l.Payers.ShouldBe([new Payer(Wilma, 100)]),
                l => l.Beneficiary.ShouldBe(Beneficiary.ForMember(Wilma)),
                l => l.PayslipId.ShouldBeNull(),
                l => l.PayslipKind.ShouldBeNull(),
                l => l.TakesPayments.ShouldBeTrue());
        }

        void ItShouldPutTheNetPayInThePayslipsCategory()
        {
            Category category = budget.Categories.ShouldHaveSingleItem();
            category.ShouldSatisfyAllConditions(
                c => c.Name.ShouldBe(BudgetAggregate.PayslipCategoryName),
                c => c.IsTopLevel.ShouldBeTrue(),
                c => budget.Lines.Single().CategoryId.ShouldBe(c.Id));
        }

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldContain(
            new PayslipAddedEvent(budget.Id, result.Value.Id, Wilma, "Main job"));
    }

    [Test]
    public void AMemberCanHaveSeveralPayslipsInOnePayslipsCategory()
    {
        BudgetAggregate budget = NewBudget();

        Payslip first = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        Payslip second = budget.AddPayslip("Side job", Wilma, Members(Wilma)).Value;

        ItShouldKeepBoth();
        ItShouldShareTheCategory();

        void ItShouldKeepBoth() => budget.Payslips.ShouldBe([first, second]);

        void ItShouldShareTheCategory()
        {
            budget.Categories.ShouldHaveSingleItem();
            budget.Lines.Count.ShouldBe(2);
        }
    }

    [Test]
    public void ANetPayCanSitInAChosenCategory()
    {
        BudgetAggregate budget = NewBudget();
        Category salary = budget.AddCategory("Salary", parentId: null).Value;

        Result<Payslip, BudgetError> result = budget.AddPayslip("Main job", Wilma, Members(Wilma), salary.Id);

        ItShouldUseThatCategory();

        void ItShouldUseThatCategory() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => budget.Categories.ShouldHaveSingleItem().ShouldBeSameAs(salary),
            r => budget.Lines.Single().CategoryId.ShouldBe(salary.Id));
    }

    [Test]
    public void APayslipIsRefusedForABadNameOrAStrangerOrACategoryThatCantHoldIt()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", parentId: null).Value;
        budget.AddCategory("Rent", home.Id);

        Result<Payslip, BudgetError> blank = budget.AddPayslip("  ", Wilma, Members(Wilma));
        Result<Payslip, BudgetError> tooLong = budget.AddPayslip(new string('a', Payslip.MaxNameLength + 1), Wilma, Members(Wilma));
        Result<Payslip, BudgetError> stranger = budget.AddPayslip("Main job", Pieter, Members(Wilma));
        Result<Payslip, BudgetError> missing = budget.AddPayslip("Main job", Wilma, Members(Wilma), CategoryId.NewId());
        Result<Payslip, BudgetError> notLowest = budget.AddPayslip("Main job", Wilma, Members(Wilma), home.Id);

        ItShouldRefuseTheName();
        ItShouldRefuseAMemberWhoHasNotSignedIn();
        ItShouldRefuseTheCategory();
        ItShouldAddNothing();

        void ItShouldRefuseTheName()
        {
            blank.Error.ShouldBeOfType<InvalidPayslipNameError>().Code.ShouldBe("Budget.InvalidPayslipName");
            tooLong.Error.ShouldBeOfType<InvalidPayslipNameError>();
        }

        void ItShouldRefuseAMemberWhoHasNotSignedIn() =>
            stranger.Error.ShouldBeOfType<PayslipOwnerNotAMemberError>().UserId.ShouldBe(Pieter);

        void ItShouldRefuseTheCategory()
        {
            missing.Error.ShouldBeOfType<CategoryNotFoundError>();
            notLowest.Error.ShouldBeOfType<CategoryNotLowestLevelError>();
        }

        void ItShouldAddNothing()
        {
            budget.Payslips.ShouldBeEmpty();
            budget.Lines.ShouldBeEmpty();
        }
    }

    [Test]
    public void ALineIsAddedToAPayslipWithItsKind()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        Category salary = budget.AddCategory("Salary", parentId: null).Value;

        Result<Line, BudgetError> result = budget.AddLine(
            new NewLine(
                salary.Id,
                "Basic salary",
                LineDirection.Income,
                LineType.Fixed,
                [],
                Beneficiary.ForMember(Wilma),
                PayslipId: payslip.Id,
                PayslipKind: PayslipKind.Earning),
            Members(Wilma),
            new HashSet<BeneficiaryTagId>());

        ItShouldBeAPayslipLine();
        ItShouldTakeNoPayments();
        ItShouldDefaultTheWhoPaysToTheOwner();

        void ItShouldBeAPayslipLine() => result.Value.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBe(payslip.Id),
            l => l.PayslipKind.ShouldBe(PayslipKind.Earning));

        void ItShouldTakeNoPayments() => result.Value.TakesPayments.ShouldBeFalse();

        void ItShouldDefaultTheWhoPaysToTheOwner() => result.Value.Payers.ShouldBe([new Payer(Wilma, 100)]);
    }

    [Test]
    public void ALineAddedToAPayslipWithoutABeneficiaryIsForTheOwner()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        NewLine line = PayslipLine(budget, payslip, PayslipKind.Earning) with { Beneficiary = null };

        Result<Line, BudgetError> result = budget.AddLine(line, Members(), NoTags);
        Result<Line, BudgetError> noPayslip = budget.AddLine(
            line with { PayslipId = null, PayslipKind = null, Payers = [new Payer(Wilma, 100)] }, Members(Wilma), NoTags);

        ItShouldBeForTheOwner();
        ItShouldBePaidByTheOwner();
        ItShouldNeedABeneficiaryWithoutAPayslip();

        void ItShouldBeForTheOwner() => result.Value.Beneficiary.ShouldBe(Beneficiary.ForMember(Wilma));

        void ItShouldBePaidByTheOwner() => result.Value.Payers.ShouldBe([new Payer(Wilma, 100)]);

        void ItShouldNeedABeneficiaryWithoutAPayslip() => noPayslip.Error.ShouldBeOfType<InvalidBeneficiaryError>();
    }

    [Test]
    [Arguments(PayslipKind.Earning)]
    [Arguments(PayslipKind.CompanyContribution)]
    [Arguments(PayslipKind.DeductionBeforeTax)]
    [Arguments(PayslipKind.Tax)]
    [Arguments(PayslipKind.DeductionAfterTax)]
    public void EveryPayslipKindCanBeUsed(PayslipKind kind)
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;

        Result<Line, BudgetError> result = budget.AddLine(PayslipLine(budget, payslip, kind), Members(Wilma), NoTags);

        ItShouldKeepTheKind();

        void ItShouldKeepTheKind() => result.Value.PayslipKind.ShouldBe(kind);
    }

    [Test]
    public void APayslipLineIsRefusedWithoutAKindOrForAPayslipTheBudgetDoesNotHave()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        NewLine line = PayslipLine(budget, payslip, PayslipKind.Tax);

        Result<Line, BudgetError> noKind = budget.AddLine(line with { PayslipKind = null }, Members(Wilma), NoTags);
        Result<Line, BudgetError> badKind = budget.AddLine(line with { PayslipKind = (PayslipKind)99 }, Members(Wilma), NoTags);
        Result<Line, BudgetError> kindOnly = budget.AddLine(line with { PayslipId = null }, Members(Wilma), NoTags);
        Result<Line, BudgetError> unknown = budget.AddLine(line with { PayslipId = PayslipId.NewId() }, Members(Wilma), NoTags);

        ItShouldRefuseAMissingOrUnknownKind();
        ItShouldRefuseAKindWithoutAPayslip();
        ItShouldRefuseAnUnknownPayslip();

        void ItShouldRefuseAMissingOrUnknownKind()
        {
            noKind.Error.ShouldBeOfType<InvalidPayslipKindError>().Code.ShouldBe("Budget.InvalidPayslipKind");
            badKind.Error.ShouldBeOfType<InvalidPayslipKindError>();
        }

        void ItShouldRefuseAKindWithoutAPayslip() =>
            kindOnly.Error.ShouldBeOfType<InvalidPayslipLineError>().Code.ShouldBe("Budget.InvalidPayslipLine");

        void ItShouldRefuseAnUnknownPayslip() => unknown.Error.ShouldBeOfType<PayslipNotFoundError>();
    }

    [Test]
    public void ALineOutsideAPayslipTakesPayments()
    {
        BudgetAggregate budget = NewBudget();
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Line line = budget.AddLine(
            new NewLine(water.Id, "Water", LineDirection.Expense, LineType.Variable, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members(Wilma),
            NoTags).Value;

        ItShouldTakePayments();

        void ItShouldTakePayments() => line.TakesPayments.ShouldBeTrue();
    }

    [Test]
    public void ANetPayWithoutACategoryGoesInASubcategoryWhenThePayslipsCategoryHasSubcategories()
    {
        BudgetAggregate budget = NewBudget();
        Category payslips = budget.AddCategory(BudgetAggregate.PayslipCategoryName, parentId: null).Value;
        Category bonuses = budget.AddCategory("Bonuses", payslips.Id).Value;

        Result<Payslip, BudgetError> first = budget.AddPayslip("Main job", Wilma, Members(Wilma));
        Result<Payslip, BudgetError> second = budget.AddPayslip("Side job", Wilma, Members(Wilma));

        ItShouldAddBoth();
        ItShouldMakeOneSubcategoryUnderPayslipsForBothNetPays();

        void ItShouldAddBoth() => (first.IsSuccess && second.IsSuccess).ShouldBeTrue();

        void ItShouldMakeOneSubcategoryUnderPayslipsForBothNetPays()
        {
            Category made = budget.Categories.Single(c => c.ParentId == payslips.Id && c.Id != bonuses.Id);
            made.Name.ShouldBe(BudgetAggregate.PayslipCategoryName);
            budget.Lines.ShouldAllBe(l => l.CategoryId == made.Id);
            budget.Lines.Count.ShouldBe(2);
        }
    }

    [Test]
    public void ANetPayWithoutACategoryFollowsTheOtherPayslipsIntoARenamedCategory()
    {
        BudgetAggregate budget = NewBudget();
        Payslip first = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        Category payslips = budget.Categories.Single();
        budget.UpdateCategory(payslips.Id, "Salary", move: false, parentId: null).IsSuccess.ShouldBeTrue();

        Result<Payslip, BudgetError> second = budget.AddPayslip("Side job", Pieter, Members(Pieter));

        ItShouldBeAdded();
        ItShouldPutItsNetPayWithTheFirst();
        ItShouldMakeNoPayslipsCategory();

        void ItShouldBeAdded() => second.IsSuccess.ShouldBeTrue();

        void ItShouldPutItsNetPayWithTheFirst() =>
            NetPayOf(budget, second.Value).CategoryId.ShouldBe(NetPayOf(budget, first).CategoryId);

        void ItShouldMakeNoPayslipsCategory() => budget.Categories.ShouldHaveSingleItem().Name.ShouldBe("Salary");
    }

    [Test]
    public void ANetPayWithoutACategoryGoesWhereMostPayslipsAre()
    {
        BudgetAggregate budget = NewBudget();
        Category wages = budget.AddCategory("Wages", parentId: null).Value;
        Category income = budget.AddCategory("Income", parentId: null).Value;
        budget.AddPayslip("Main job", Wilma, Members(Wilma), income.Id).IsSuccess.ShouldBeTrue();
        budget.AddPayslip("Side job", Wilma, Members(Wilma), wages.Id).IsSuccess.ShouldBeTrue();
        budget.AddPayslip("Weekend job", Wilma, Members(Wilma), wages.Id).IsSuccess.ShouldBeTrue();

        Payslip added = budget.AddPayslip("Night job", Pieter, Members(Pieter)).Value;

        ItShouldGoWithTheMost();

        void ItShouldGoWithTheMost() => NetPayOf(budget, added).CategoryId.ShouldBe(wages.Id);
    }

    [Test]
    public void ANetPayWithoutACategoryGoesInTheCategoryWhoseNameComesFirstOnATie()
    {
        BudgetAggregate budget = NewBudget();
        Category wages = budget.AddCategory("Wages", parentId: null).Value;
        Category income = budget.AddCategory("income", parentId: null).Value;
        budget.AddPayslip("Main job", Wilma, Members(Wilma), wages.Id).IsSuccess.ShouldBeTrue();
        budget.AddPayslip("Side job", Wilma, Members(Wilma), income.Id).IsSuccess.ShouldBeTrue();

        Payslip added = budget.AddPayslip("Night job", Pieter, Members(Pieter)).Value;

        ItShouldGoInTheFirstByName();

        void ItShouldGoInTheFirstByName() => NetPayOf(budget, added).CategoryId.ShouldBe(income.Id);
    }

    [Test]
    public void APayslipLineIsCreatedWithoutPaymentsAndAnOrdinaryLineWithThem()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;

        Line payslipLine = budget.AddLine(PayslipLine(budget, payslip, PayslipKind.Earning), Members(Wilma), NoTags).Value;
        Line ordinary = budget.AddLine(
            new NewLine(water.Id, "Water", LineDirection.Expense, LineType.Variable, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members(Wilma),
            NoTags).Value;

        ItShouldNotTakePaymentsOnAPayslipLine();
        ItShouldTakePaymentsOnAnOrdinaryLine();

        void ItShouldNotTakePaymentsOnAPayslipLine() => payslipLine.TakesPayments.ShouldBeFalse();

        void ItShouldTakePaymentsOnAnOrdinaryLine() => ordinary.TakesPayments.ShouldBeTrue();
    }

    [Test]
    public void ALineJoinsAPayslipOnEditAndStaysInItAndTakesNoPaymentsThen()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        Payslip other = budget.AddPayslip("Side job", Wilma, Members(Wilma)).Value;
        Category salary = budget.AddCategory("Salary", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(salary.Id, "Basic salary", LineDirection.Income, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.ForMember(Wilma)),
            Members(Wilma),
            NoTags).Value;
        bool takesPaymentsBefore = line.TakesPayments;

        Result<Line, BudgetError> joined = budget.EditLine(
            line.Id, new LineChanges(PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning), Members(Wilma), NoTags);
        Result<Line, BudgetError> moved = budget.EditLine(
            line.Id, new LineChanges(PayslipId: other.Id, PayslipKind: PayslipKind.Tax), Members(Wilma), NoTags);
        Result<Line, BudgetError> renamedOnly = budget.EditLine(line.Id, new LineChanges(Name: "Salary"), Members(Wilma), NoTags);

        ItShouldHaveTakenPaymentsBefore();
        ItShouldJoinThePayslip();
        ItShouldRefuseToMoveToAnotherPayslip();
        ItShouldKeepThePayslipWhenOtherThingsChange();

        void ItShouldHaveTakenPaymentsBefore() => takesPaymentsBefore.ShouldBeTrue();

        void ItShouldJoinThePayslip() => joined.IsSuccess.ShouldBeTrue();

        void ItShouldRefuseToMoveToAnotherPayslip() => moved.Error.ShouldBeOfType<PayslipLineCannotMoveError>();

        void ItShouldKeepThePayslipWhenOtherThingsChange() => renamedOnly.Value.ShouldSatisfyAllConditions(
            l => l.PayslipId.ShouldBe(payslip.Id),
            l => l.PayslipKind.ShouldBe(PayslipKind.Earning),
            l => l.TakesPayments.ShouldBeFalse(),
            l => l.Name.ShouldBe("Salary"));
    }

    [Test]
    public void APayslipEditIsRefusedWithoutAKindForAnUnknownPayslipOrOnTheNetPay()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        Category salary = budget.AddCategory("Salary", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(salary.Id, "Basic salary", LineDirection.Income, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.ForMember(Wilma)),
            Members(Wilma),
            NoTags).Value;

        Result<Line, BudgetError> noKind = budget.EditLine(line.Id, new LineChanges(PayslipId: payslip.Id), Members(Wilma), NoTags);
        Result<Line, BudgetError> badKind = budget.EditLine(
            line.Id, new LineChanges(PayslipId: payslip.Id, PayslipKind: (PayslipKind)99), Members(Wilma), NoTags);
        Result<Line, BudgetError> kindOnly = budget.EditLine(
            line.Id, new LineChanges(PayslipKind: PayslipKind.Tax), Members(Wilma), NoTags);
        Result<Line, BudgetError> unknown = budget.EditLine(
            line.Id, new LineChanges(PayslipId: PayslipId.NewId(), PayslipKind: PayslipKind.Tax), Members(Wilma), NoTags);
        Result<Line, BudgetError> netPay = budget.EditLine(
            payslip.NetPayLineId, new LineChanges(PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning), Members(Wilma), NoTags);

        ItShouldRefuseAMissingOrUnknownKind();
        ItShouldRefuseAKindWithoutAPayslip();
        ItShouldRefuseAnUnknownPayslip();
        ItShouldRefuseToMakeTheNetPayAPayslipLine();
        ItShouldChangeNothing();

        void ItShouldRefuseAMissingOrUnknownKind()
        {
            noKind.Error.ShouldBeOfType<InvalidPayslipKindError>();
            badKind.Error.ShouldBeOfType<InvalidPayslipKindError>();
        }

        void ItShouldRefuseAKindWithoutAPayslip() => kindOnly.Error.ShouldBeOfType<InvalidPayslipLineError>();

        void ItShouldRefuseAnUnknownPayslip() => unknown.Error.ShouldBeOfType<PayslipNotFoundError>();

        void ItShouldRefuseToMakeTheNetPayAPayslipLine() => netPay.Error.ShouldBeOfType<InvalidPayslipLineError>();

        void ItShouldChangeNothing()
        {
            line.PayslipId.ShouldBeNull();
            line.TakesPayments.ShouldBeTrue();
        }
    }

    [Test]
    public void AMembersPayslipNamesAreTheirOwnIgnoringCase()
    {
        BudgetAggregate budget = NewBudget();
        Payslip main = budget.AddPayslip("Main job", Wilma, Members(Wilma, Pieter)).Value;
        Payslip side = budget.AddPayslip("Side job", Wilma, Members(Wilma, Pieter)).Value;

        Result<Payslip, BudgetError> repeated = budget.AddPayslip("  MAIN JOB ", Wilma, Members(Wilma, Pieter));
        Result<Payslip, BudgetError> otherOwner = budget.AddPayslip("Main job", Pieter, Members(Wilma, Pieter));
        Result<Payslip, BudgetError> renamedToAnother = budget.RenamePayslip(side.Id, "main JOB");
        Result<Payslip, BudgetError> renamedToItsOwnInAnotherCase = budget.RenamePayslip(main.Id, "MAIN job");

        ItShouldRefuseTheSameOwnersRepeatedName();
        ItShouldAllowAnotherOwnerTheName();
        ItShouldRefuseARenameToAnotherPayslipsName();
        ItShouldAllowARenameToItsOwnNameInAnotherCase();

        void ItShouldRefuseTheSameOwnersRepeatedName() => repeated.ShouldSatisfyAllConditions(
            r => r.Error.ShouldBeOfType<PayslipNameTakenError>().Code.ShouldBe("Budget.PayslipNameTaken"),
            r => budget.Payslips.Count(p => p.OwnerId == Wilma).ShouldBe(2),
            r => budget.Lines.Count.ShouldBe(3));

        void ItShouldAllowAnotherOwnerTheName() => otherOwner.IsSuccess.ShouldBeTrue();

        void ItShouldRefuseARenameToAnotherPayslipsName() => renamedToAnother.ShouldSatisfyAllConditions(
            r => r.Error.ShouldBeOfType<PayslipNameTakenError>(),
            r => side.Name.ShouldBe("Side job"));

        void ItShouldAllowARenameToItsOwnNameInAnotherCase() => renamedToItsOwnInAnotherCase.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => main.Name.ShouldBe("MAIN job"));
    }

    [Test]
    public void APayslipIsRenamed()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;

        Result<Payslip, BudgetError> renamed = budget.RenamePayslip(payslip.Id, "  Day job ");
        Result<Payslip, BudgetError> blank = budget.RenamePayslip(payslip.Id, " ");
        Result<Payslip, BudgetError> unknown = budget.RenamePayslip(PayslipId.NewId(), "Day job");

        ItShouldKeepTheNewName();
        ItShouldAnnounceTheNewName();
        ItShouldRefuseABlankNameAndAnUnknownPayslip();

        void ItShouldAnnounceTheNewName() => budget.DomainEvents.ShouldContain(
            new PayslipRenamedEvent(budget.Id, payslip.Id, "Day job"));

        void ItShouldKeepTheNewName() => renamed.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => payslip.Name.ShouldBe("Day job"),
            r => payslip.OwnerId.ShouldBe(Wilma),
            r => budget.Lines.Single(l => l.Id == payslip.NetPayLineId).Name.ShouldBe("Day job net pay"));

        void ItShouldRefuseABlankNameAndAnUnknownPayslip()
        {
            blank.Error.ShouldBeOfType<InvalidPayslipNameError>();
            unknown.Error.ShouldBeOfType<PayslipNotFoundError>();
            payslip.Name.ShouldBe("Day job");
        }
    }

    [Test]
    public void APayslipWithOnlyItsNetPayIsRemovedWithIt()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;

        LineId netPay = payslip.NetPayLineId;
        string netPayName = budget.Lines.Single().Name;
        CategoryId category = budget.Lines.Single().CategoryId;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> removed = budget.RemovePayslip(payslip.Id, false, false);

        ItShouldRemoveThePayslipAndItsNetPay();
        ItShouldAnnounceBoth();

        void ItShouldRemoveThePayslipAndItsNetPay() => removed.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => budget.Payslips.ShouldBeEmpty(),
            r => budget.Lines.ShouldBeEmpty());

        void ItShouldAnnounceBoth() => budget.DomainEvents.ShouldBe(
        [
            new LineRemovedEvent(budget.Id, netPay, category, netPayName),
            new PayslipRemovedEvent(budget.Id, payslip.Id, Wilma, "Main job")
        ]);
    }

    [Test]
    [Arguments(true, false, "Main job net pay has payments, so the payslip can't be removed.")]
    [Arguments(false, true, "Main job net pay has an amount planned in a month that is already frozen, so the payslip can't be removed.")]
    public void APayslipWhoseNetPayIsInUseIsNotRemoved(bool hasPayments, bool hasFrozenPlannedAmount, string reason)
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> removed = budget.RemovePayslip(payslip.Id, hasPayments, hasFrozenPlannedAmount);

        ItShouldRefuseBecauseTheNetPayIsInUse();
        ItShouldChangeNothing();

        void ItShouldRefuseBecauseTheNetPayIsInUse() => removed.Error.ShouldBeOfType<LineInUseError>().ShouldSatisfyAllConditions(
            e => e.LineId.ShouldBe(payslip.NetPayLineId),
            e => e.Code.ShouldBe("Budget.LineInUse"),
            e => e.Message.ShouldBe(reason));

        void ItShouldChangeNothing() => budget.ShouldSatisfyAllConditions(
            b => b.Payslips.ShouldHaveSingleItem(),
            b => b.Lines.ShouldHaveSingleItem(),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void APayslipWithOtherLinesIsNotRemoved()
    {
        BudgetAggregate budget = NewBudget();
        Payslip payslip = budget.AddPayslip("Main job", Wilma, Members(Wilma)).Value;
        budget.AddLine(PayslipLine(budget, payslip, PayslipKind.Earning), Members(Wilma), NoTags);

        UnitResult<BudgetError> removed = budget.RemovePayslip(payslip.Id, false, false);
        UnitResult<BudgetError> unknown = budget.RemovePayslip(PayslipId.NewId(), false, false);

        ItShouldRefuse();
        ItShouldKeepEverything();

        void ItShouldRefuse()
        {
            removed.Error.ShouldBeOfType<PayslipHasLinesError>().Code.ShouldBe("Budget.PayslipHasLines");
            unknown.Error.ShouldBeOfType<PayslipNotFoundError>();
        }

        void ItShouldKeepEverything()
        {
            budget.Payslips.ShouldHaveSingleItem();
            budget.Lines.Count.ShouldBe(2);
        }
    }

    private static IReadOnlySet<BeneficiaryTagId> NoTags { get; } = new HashSet<BeneficiaryTagId>();

    private static IReadOnlySet<UserId> Members(params UserId[] members) => members.ToHashSet();

    private static Line NetPayOf(BudgetAggregate budget, Payslip payslip) => budget.Lines.Single(l => l.Id == payslip.NetPayLineId);

    private static NewLine PayslipLine(BudgetAggregate budget, Payslip payslip, PayslipKind kind) => new(
        budget.Categories.First().Id,
        "Basic salary",
        LineDirection.Income,
        LineType.Fixed,
        [],
        Beneficiary.ForMember(Wilma),
        PayslipId: payslip.Id,
        PayslipKind: kind);

    private static BudgetAggregate NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        budget.ClearDomainEvents();
        return budget;
    }
}
