using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class PaymentTests
{
    private const int Year = 2027;

    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();
    private static readonly DateOnly March = new(Year, 3, 14);

    // Budget lines

    [Test]
    public void ALineTakesPaymentsUnlessItSaysOtherwise()
    {
        Fixture f = new();

        ItShouldTakePaymentsByDefault();

        void ItShouldTakePaymentsByDefault() => f.Water.TakesPayments.ShouldBeTrue();
    }

    [Test]
    public void ALineCanBeAddedThatTakesNoPayments()
    {
        Fixture f = new();

        Line payslip = f.AddLine(f.Pay, "Payslip", LineDirection.Income, takesPayments: false);

        ItShouldTakeNoPayments();

        void ItShouldTakeNoPayments() => payslip.TakesPayments.ShouldBeFalse();
    }

    // Recording

    [Test]
    public void AnExpensePaymentIsRecordedOnALine()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget,
            f.Expense(500m, f.Split(f.Water, 500m)) with { Note = "  Municipality  " });

        ItShouldBeRecorded();
        ItShouldKeepWhatWasGiven();
        ItShouldSplitOnTheLine();
        ItShouldAnnounceIt();

        void ItShouldBeRecorded() => result.ShouldSatisfyAllConditions(
            r => r.IsSuccess.ShouldBeTrue(),
            r => r.Value.Id.Value.ShouldNotBe(Guid.Empty),
            r => r.Value.BudgetId.ShouldBe(f.Budget.Id),
            r => r.Value.IsNothingThisMonth.ShouldBeFalse());

        void ItShouldKeepWhatWasGiven() => result.Value.ShouldSatisfyAllConditions(
            p => p.Kind.ShouldBe(PaymentKind.ExpensePayment),
            p => p.Date.ShouldBe(March),
            p => p.Amount.Amount.ShouldBe(500m),
            p => p.Amount.Currency.ShouldBe("ZAR"),
            p => p.MemberId.ShouldBe(Wilma),
            p => p.Note.ShouldBe("Municipality"));

        void ItShouldSplitOnTheLine() => result.Value.Splits.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            s => s.PaymentId.ShouldBe(result.Value.Id),
            s => s.LineId.ShouldBe(f.Water.Id),
            s => s.CategoryId.ShouldBeNull(),
            s => s.Amount.Amount.ShouldBe(500m),
            s => s.IsUnsorted.ShouldBeFalse());

        void ItShouldAnnounceIt() => result.Value.DomainEvents.ShouldHaveSingleItem().ShouldBe(
            new PaymentRecordedEvent(f.Budget.Id, result.Value.Id, PaymentKind.ExpensePayment, March, Rands(500m)));
    }

    [Test]
    public void APaymentIsSplitAcrossLinesAndAnUnsortedCategory()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget,
            f.Expense(1000m, f.Split(f.Water, 600m), f.UnsortedSplit(f.Transport, 400m)));

        ItShouldBeRecorded();
        ItShouldKeepBothSplits();

        void ItShouldBeRecorded() => result.IsSuccess.ShouldBeTrue();

        void ItShouldKeepBothSplits() => result.Value.Splits
            .Select(s => (s.LineId, s.CategoryId, s.Amount.Amount, s.IsUnsorted))
            .ShouldBe([(f.Water.Id, (CategoryId?)null, 600m, false), ((LineId?)null, f.Transport.CategoryId, 400m, true)], ignoreOrder: true);
    }

    [Test]
    public void APaymentsNoteIsOptional()
    {
        Fixture f = new();

        Payment blank = Payment.Record(f.Budget, f.Expense(10m, f.Split(f.Water, 10m)) with { Note = "   " }).Value;
        Payment none = Payment.Record(f.Budget, f.Expense(10m, f.Split(f.Water, 10m)) with { Note = null }).Value;

        ItShouldKeepNoNote();

        void ItShouldKeepNoNote() => new[] { blank.Note, none.Note }.ShouldAllBe(note => note == null);
    }

    [Test]
    public void AnIncomePaymentIsRecordedOnAnIncomeLine()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget,
            f.Expense(30000m, f.Split(f.Salary, 30000m)) with { Kind = PaymentKind.IncomePayment });

        ItShouldBeRecorded();

        void ItShouldBeRecorded() => result.Value.Kind.ShouldBe(PaymentKind.IncomePayment);
    }

    [Test]
    public void ARefundIsRecordedOnAnExpenseLine()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget,
            f.Expense(120m, f.Split(f.Water, 120m)) with { Kind = PaymentKind.Refund });

        ItShouldBeRecorded();

        void ItShouldBeRecorded() => result.Value.Kind.ShouldBe(PaymentKind.Refund);
    }

    [Test]
    public void APaymentOnAFrozenMonthIsRecorded()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget,
            f.Expense(10m, f.Split(f.Water, 10m)) with { Date = new DateOnly(Year, 1, 1) });

        ItShouldBeRecorded();

        void ItShouldBeRecorded() => result.IsSuccess.ShouldBeTrue();
    }

    // Invariants

    [Test]
    public void APaymentWithoutAKindIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> unset = Payment.Record(f.Budget, f.Expense(10m, f.Split(f.Water, 10m)) with { Kind = null });
        Result<Payment, PaymentError> unknown = Payment.Record(
            f.Budget, f.Expense(10m, f.Split(f.Water, 10m)) with { Kind = (PaymentKind)99 });

        ItShouldBeRefused();

        void ItShouldBeRefused() => new[] { unset, unknown }.ShouldAllBe(r => r.Error is InvalidPaymentKindError);
    }

    [Test]
    public void APaymentOfZeroOrLessIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> zero = Payment.Record(f.Budget, f.Expense(0m, f.Split(f.Water, 0m)));
        Result<Payment, PaymentError> negative = Payment.Record(f.Budget, f.Expense(-5m, f.Split(f.Water, -5m)));

        ItShouldBeRefused();
        ItShouldHaveNoPaymentToKeep();

        void ItShouldBeRefused() => new[] { zero, negative }.ShouldAllBe(r => r.Error is InvalidPaymentAmountError);

        void ItShouldHaveNoPaymentToKeep() => zero.IsFailure.ShouldBeTrue();
    }

    [Test]
    public void APaymentThatRoundsToR0IsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(f.Budget, f.Expense(0.004m, f.Split(f.Water, 0.004m)));

        ItShouldBeRefusedAsAnAmountOfZero();

        void ItShouldBeRefusedAsAnAmountOfZero() => result.Error.ShouldBeOfType<InvalidPaymentAmountError>();
    }

    [Test]
    public void APaymentOrSplitAboveTheStoredMaximumIsRefused()
    {
        Fixture f = new();
        decimal tooMuch = 1e20m;

        Result<Payment, PaymentError> payment = Payment.Record(f.Budget, f.Expense(tooMuch, f.Split(f.Water, 10m)));
        Result<Payment, PaymentError> split = Payment.Record(f.Budget, f.Expense(10m, f.Split(f.Water, tooMuch)));

        ItShouldBeRefused();

        void ItShouldBeRefused() => new[] { payment, split }.ShouldAllBe(r => r.Error is InvalidPaymentAmountError);
    }

    [Test]
    public void APaymentNotInRandsIsRefused()
    {
        Fixture f = new();
        Money dollars = Money.Create(10m, "USD").Value;

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget,
            new NewPayment(PaymentKind.ExpensePayment, March, dollars, Wilma, null, [new NewPaymentSplit(f.Water.Id, null, dollars)]));

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidPaymentAmountError>();
    }

    [Test]
    public void ASplitOfZeroOrLessIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> zero = Payment.Record(
            f.Budget, f.Expense(100m, f.Split(f.Water, 100m), f.Split(f.Water, 0m)));
        Result<Payment, PaymentError> negative = Payment.Record(
            f.Budget, f.Expense(100m, f.Split(f.Water, 150m), f.Split(f.Water, -50m)));

        ItShouldBeRefused();

        void ItShouldBeRefused() => new[] { zero, negative }.ShouldAllBe(r => r.Error is InvalidPaymentAmountError);
    }

    [Test]
    public void ALongNoteIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget,
            f.Expense(10m, f.Split(f.Water, 10m)) with { Note = new string('x', Payment.MaxNoteLength + 1) });

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<InvalidPaymentNoteError>();
    }

    [Test]
    public void APaymentWithoutSplitsIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(f.Budget, f.Expense(10m));

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PaymentNeedsSplitsError>();
    }

    [Test]
    public void SplitsThatDoNotAddUpAreRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> tooLittle = Payment.Record(
            f.Budget, f.Expense(1000m, f.Split(f.Water, 600m), f.UnsortedSplit(f.Transport, 300m)));
        Result<Payment, PaymentError> over = Payment.Record(f.Budget, f.Expense(1000m, f.Split(f.Water, 1000.01m)));

        ItShouldBeRefused();
        ItShouldSayWhatTheyAddUpTo();

        void ItShouldBeRefused() => new[] { tooLittle, over }.ShouldAllBe(r => r.Error is SplitsDoNotAddUpError);

        void ItShouldSayWhatTheyAddUpTo() => tooLittle.Error.ShouldBeOfType<SplitsDoNotAddUpError>().ShouldSatisfyAllConditions(
            e => e.Amount.ShouldBe(1000m),
            e => e.SplitsTotal.ShouldBe(900m));
    }

    [Test]
    public void ASplitOnNeitherOrBothOfALineAndACategoryIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> neither = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(null, null, Rands(10m))));
        Result<Payment, PaymentError> both = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(f.Water.Id, f.Water.CategoryId, Rands(10m))));

        ItShouldBeRefused();

        void ItShouldBeRefused() => new[] { neither, both }.ShouldAllBe(r => r.Error is InvalidSplitTargetError);
    }

    [Test]
    public void AnExpensePaymentOnAnIncomeLineIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> expense = Payment.Record(f.Budget, f.Expense(10m, f.Split(f.Salary, 10m)));
        Result<Payment, PaymentError> refund = Payment.Record(
            f.Budget, f.Expense(10m, f.Split(f.Salary, 10m)) with { Kind = PaymentKind.Refund });

        ItShouldBeRefused();
        ItShouldNameTheLineAndKind();

        void ItShouldBeRefused() => new[] { expense, refund }.ShouldAllBe(r => r.Error is PaymentKindDoesNotSuitLineError);

        void ItShouldNameTheLineAndKind() => refund.Error.ShouldBeOfType<PaymentKindDoesNotSuitLineError>().ShouldSatisfyAllConditions(
            e => e.LineId.ShouldBe(f.Salary.Id),
            e => e.Kind.ShouldBe(PaymentKind.Refund));
    }

    [Test]
    public void AnIncomePaymentOnAnExpenseLineIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget, f.Expense(10m, f.Split(f.Water, 10m)) with { Kind = PaymentKind.IncomePayment });

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PaymentKindDoesNotSuitLineError>();
    }

    [Test]
    public void ASplitOnALineThatTakesNoPaymentsIsRefused()
    {
        Fixture f = new();
        Line payslip = f.AddLine(f.Pay, "Payslip", LineDirection.Income, takesPayments: false);

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget, f.Expense(10m, f.Split(payslip, 10m)) with { Kind = PaymentKind.IncomePayment });

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<LineTakesNoPaymentsError>().LineId.ShouldBe(payslip.Id);
    }

    [Test]
    public void ASplitOnALineTheBudgetDoesNotHaveIsRefused()
    {
        Fixture f = new();
        LineId elsewhere = LineId.NewId();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(elsewhere, null, Rands(10m))));

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PaymentLineNotFoundError>().LineId.ShouldBe(elsewhere);
    }

    [Test]
    public void ASplitOnALineOfAnotherYearsBudgetIsRefused()
    {
        Fixture f = new();
        Fixture lastYear = new(Year - 1);

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget, f.Expense(10m, f.Split(lastYear.Water, 10m)));

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PaymentLineNotFoundError>();
    }

    [Test]
    public void AnUnsortedSplitOnACategoryTheBudgetDoesNotHaveIsRefused()
    {
        Fixture f = new();
        Fixture lastYear = new(Year - 1);

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget, f.Expense(10m, f.UnsortedSplit(lastYear.Transport, 10m)));

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PaymentCategoryNotFoundError>();
    }

    [Test]
    public void AnUnsortedSplitOnACategoryWithSubcategoriesIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(null, f.Home.Id, Rands(10m))));

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<UnsortedCategoryNotLowestLevelError>().CategoryId.ShouldBe(f.Home.Id);
    }

    [Test]
    public void AnUnsortedSplitMustSuitTheKindOfTheCategorysLines()
    {
        Fixture f = new();
        Category pay = f.Budget.AddCategory("Income only", parentId: null).Value;
        f.AddLine(pay, "Salary 2", LineDirection.Income);
        Category empty = f.Budget.AddCategory("Spare", parentId: null).Value;
        Category mixed = f.Budget.AddCategory("Mixed", parentId: null).Value;
        f.AddLine(mixed, "Mixed in", LineDirection.Income);
        f.AddLine(mixed, "Mixed out", LineDirection.Expense);

        Result<Payment, PaymentError> expenseOnIncomeOnly = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(null, pay.Id, Rands(10m))));
        Result<Payment, PaymentError> incomeOnIncomeOnly = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(null, pay.Id, Rands(10m))) with { Kind = PaymentKind.IncomePayment });
        Result<Payment, PaymentError> onACategoryWithNoLines = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(null, empty.Id, Rands(10m))));
        Result<Payment, PaymentError> onAMixedCategory = Payment.Record(
            f.Budget, f.Expense(10m, new NewPaymentSplit(null, mixed.Id, Rands(10m))));

        ItShouldRefuseTheOtherKind();
        ItShouldAcceptTheCategorysOwnKind();
        ItShouldAcceptACategoryWithNoLines();
        ItShouldAcceptACategoryWithLinesOfBothKinds();

        void ItShouldRefuseTheOtherKind() => expenseOnIncomeOnly.Error
            .ShouldBeOfType<UnsortedCategoryKindMismatchError>().ShouldSatisfyAllConditions(
                e => e.CategoryId.ShouldBe(pay.Id),
                e => e.Kind.ShouldBe(PaymentKind.ExpensePayment));

        void ItShouldAcceptTheCategorysOwnKind() => incomeOnIncomeOnly.IsSuccess.ShouldBeTrue();

        void ItShouldAcceptACategoryWithNoLines() => onACategoryWithNoLines.IsSuccess.ShouldBeTrue();

        void ItShouldAcceptACategoryWithLinesOfBothKinds() => onAMixedCategory.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void APaymentDatedInAnotherYearThanTheBudgetIsRefused()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.Record(
            f.Budget, f.Expense(10m, f.Split(f.Water, 10m)) with { Date = new DateOnly(Year + 1, 1, 1) });

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<PaymentDateNotInBudgetYearError>().Year.ShouldBe(Year);
    }

    // Nothing this month

    [Test]
    public void NothingThisMonthIsAnR0PaymentOnTheLine()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.RecordNothingThisMonth(
            f.Budget, f.Water.Id, month: 5, Pieter, somethingRecorded: false);

        ItShouldBeAnR0ExpensePaymentOnThe1st();
        ItShouldHaveOneR0SplitOnTheLine();
        ItShouldBeRecognisedByBeingR0();
        ItShouldAnnounceIt();

        void ItShouldBeAnR0ExpensePaymentOnThe1st() => result.Value.ShouldSatisfyAllConditions(
            p => p.Kind.ShouldBe(PaymentKind.ExpensePayment),
            p => p.Date.ShouldBe(new DateOnly(Year, 5, 1)),
            p => p.Amount.ShouldBe(Money.Zero("ZAR")),
            p => p.MemberId.ShouldBe(Pieter),
            p => p.Note.ShouldBeNull(),
            p => p.BudgetId.ShouldBe(f.Budget.Id));

        void ItShouldHaveOneR0SplitOnTheLine() => result.Value.Splits.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            s => s.LineId.ShouldBe(f.Water.Id),
            s => s.CategoryId.ShouldBeNull(),
            s => s.Amount.Amount.ShouldBe(0m));

        void ItShouldBeRecognisedByBeingR0() => result.Value.IsNothingThisMonth.ShouldBeTrue();

        void ItShouldAnnounceIt() => result.Value.DomainEvents.ShouldHaveSingleItem().ShouldBe(
            new PaymentRecordedEvent(f.Budget.Id, result.Value.Id, PaymentKind.ExpensePayment, new DateOnly(Year, 5, 1), Money.Zero("ZAR")));
    }

    [Test]
    public void NothingThisMonthOnAnIncomeLineIsAnIncomePayment()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.RecordNothingThisMonth(
            f.Budget, f.Salary.Id, month: 12, Wilma, somethingRecorded: false);

        ItShouldBeAnIncomePayment();

        void ItShouldBeAnIncomePayment() => result.Value.ShouldSatisfyAllConditions(
            p => p.Kind.ShouldBe(PaymentKind.IncomePayment),
            p => p.Date.ShouldBe(new DateOnly(Year, 12, 1)));
    }

    [Test]
    public void NothingThisMonthIsRefusedWhenSomethingIsRecordedOnTheLine()
    {
        Fixture f = new();

        Result<Payment, PaymentError> result = Payment.RecordNothingThisMonth(
            f.Budget, f.Water.Id, month: 5, Wilma, somethingRecorded: true);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<NothingThisMonthNotAllowedError>().ShouldSatisfyAllConditions(
            e => e.LineId.ShouldBe(f.Water.Id),
            e => e.Month.ShouldBe(5));
    }

    [Test]
    public void NothingThisMonthIsRefusedForAMonthThatIsNotOneOfTheTwelve()
    {
        Fixture f = new();

        Result<Payment, PaymentError> zero = Payment.RecordNothingThisMonth(f.Budget, f.Water.Id, 0, Wilma, false);
        Result<Payment, PaymentError> thirteen = Payment.RecordNothingThisMonth(f.Budget, f.Water.Id, 13, Wilma, false);

        ItShouldBeRefused();

        void ItShouldBeRefused() => new[] { zero, thirteen }.ShouldAllBe(r => r.Error is InvalidPaymentMonthError);
    }

    [Test]
    public void NothingThisMonthIsRefusedForALineTheBudgetDoesNotHaveOrThatTakesNoPayments()
    {
        Fixture f = new();
        Line payslip = f.AddLine(f.Pay, "Payslip", LineDirection.Income, takesPayments: false);

        Result<Payment, PaymentError> unknown = Payment.RecordNothingThisMonth(f.Budget, LineId.NewId(), 5, Wilma, false);
        Result<Payment, PaymentError> takesNone = Payment.RecordNothingThisMonth(f.Budget, payslip.Id, 5, Wilma, false);

        ItShouldRefuseAnUnknownLine();
        ItShouldRefuseALineThatTakesNoPayments();

        void ItShouldRefuseAnUnknownLine() => unknown.Error.ShouldBeOfType<PaymentLineNotFoundError>();

        void ItShouldRefuseALineThatTakesNoPayments() => takesNone.Error.ShouldBeOfType<LineTakesNoPaymentsError>();
    }

    // Helpers

    private static Money Rands(decimal amount) => Money.Create(amount, "ZAR").Value;

    private sealed class Fixture
    {
        public Fixture(int year = Year)
        {
            Budget = BudgetAggregate.Create(year).Value;
            Home = Budget.AddCategory("Home", parentId: null).Value;
            Category waterCategory = Budget.AddCategory("Water", Home.Id).Value;
            Transport = AddLine(Budget.AddCategory("Transport", parentId: null).Value, "Fuel", LineDirection.Expense);
            Water = AddLine(waterCategory, "Municipal water", LineDirection.Expense);
            Pay = Budget.AddCategory("Pay", parentId: null).Value;
            Salary = AddLine(Pay, "Salary", LineDirection.Income);
            Budget.ClearDomainEvents();
        }

        public BudgetAggregate Budget { get; }

        public Category Home { get; }

        public Category Pay { get; }

        public Line Water { get; }

        public Line Transport { get; }

        public Line Salary { get; }

        public Line AddLine(Category category, string name, LineDirection direction, bool takesPayments = true) =>
            Budget.AddLine(
                new NewLine(
                    category.Id,
                    name,
                    direction,
                    LineType.Variable,
                    [new Payer(Wilma, 100)],
                    Beneficiary.Household,
                    TakesPayments: takesPayments),
                new HashSet<UserId> { Wilma },
                new HashSet<BeneficiaryTagId>()).Value;

        public NewPaymentSplit Split(Line line, decimal amount) => new(line.Id, null, Rands(amount));

        // An unsorted split on the category of the line given
        public NewPaymentSplit UnsortedSplit(Line inCategoryOf, decimal amount) =>
            new(null, inCategoryOf.CategoryId, Rands(amount));

        public NewPayment Expense(decimal amount, params NewPaymentSplit[] splits) =>
            new(PaymentKind.ExpensePayment, March, Rands(amount), Wilma, null, splits);
    }
}
