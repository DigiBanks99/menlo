using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Extra payments, withdrawals and recorded repayments on the home loan of the 2027 budget: R1 000 000 owed at the end of
/// April at 10.50%, with 240 months left. The loan is set up in May and the current month moves on from there.
/// </summary>
public sealed class BudgetHomeLoanPaymentsTests
{
    private const decimal Repayment = 9_983.80m;

    private static readonly UserId Wilma = UserId.NewId();
    private static readonly HashSet<UserId> Members = [Wilma];
    private static readonly DateOnly May = new(2027, 5, 1);
    private static readonly DateOnly June = new(2027, 6, 1);
    private static readonly DateOnly July = new(2027, 7, 1);

    private readonly BudgetAggregate _budget = BudgetAggregate.Create(2027).Value;
    private readonly HomeLoan _loan;

    public BudgetHomeLoanPaymentsTests() =>
        _loan = _budget.SetUpHomeLoan(
            new HomeLoanSetup(
                Rand(1_000_000),
                new DateOnly(2027, 4, 1),
                240,
                [new Dated<InterestRate>(InterestRate.Create(10.5m).Value, new DateOnly(2027, 1, 1))],
                new NewHomeLoanLine(),
                new NewHomeLoanLine(),
                new NewHomeLoanLine(),
                null,
                null,
                null,
                [new Payer(Wilma, 100)]),
            Members,
            May).Value;

    [Test]
    public void APastMonthCountsOnlyTheExtraPaymentsThatAreRecorded()
    {
        PlanExtra(5, 5_000);
        decimal withThePlan = OwedAtTheEndOf(5, May);

        _budget.PlanHomeLoan(June);
        decimal withoutIt = OwedAtTheEndOf(5, June);
        Record(June, Paid(Extra, 5, 31, 3_000));

        withoutIt.ShouldBe(withThePlan + 5_000m);
        OwedAtTheEndOf(5, June).ShouldBeInRange(withoutIt - 3_001m, withoutIt - 3_000m);
    }

    [Test]
    [Arguments(2_000, 5_000)]
    [Arguments(8_000, 8_000)]
    public void TheCurrentMonthCountsThePlannedExtraPaymentOrWhatIsRecordedWhenThatIsMore(decimal recorded, decimal counts)
    {
        PlanExtra(5, 5_000);

        Record(May, Paid(Extra, 5, 10, recorded));

        _budget.HomeLoanMonths(May)[0].ExtraPayments.Amount.ShouldBe(counts);
    }

    [Test]
    public void AComingMonthCountsThePlannedExtraPayment()
    {
        PlanExtra(8, 5_000);

        Record(May, Paid(Extra, 8, 1, 9_000));

        _budget.HomeLoanMonths(May)[3].ExtraPayments.Amount.ShouldBe(5_000m);
        RepaymentIn(8).ShouldBe(Repayment);
        RepaymentIn(9).ShouldBeLessThan(Repayment);
    }

    [Test]
    public void APastMonthsRepaymentIsWhatIsRecordedOnTheInterestAndTheCapitalTogether()
    {
        Record(June, Paid(_loan.InterestLineId, 5, 25, 9_000), Paid(_loan.CapitalLineId, 5, 25, 3_000));

        HomeLoanMonth may = _budget.HomeLoanMonths(June)[0];
        may.Interest.Amount.ShouldBe(8_917.81m);
        may.Capital.Amount.ShouldBe(12_000m - 8_917.81m);
        RepaymentIn(6).ShouldBeLessThan(Repayment);
    }

    [Test]
    public void APastMonthWithNothingRecordedWasRepaidAsPlanned()
    {
        decimal june = RepaymentIn(6);

        _budget.PlanHomeLoan(July);

        _budget.HomeLoanMonths(July)[0].Capital.Amount.ShouldBe(Repayment - 8_917.81m);
        RepaymentIn(7).ShouldBe(june);
    }

    [Test]
    public void TheCurrentMonthsRepaymentIsAsPlannedWhateverIsRecorded()
    {
        IReadOnlyList<HomeLoanMonth> before = _budget.HomeLoanMonths(May);

        Record(May, Paid(_loan.CapitalLineId, 5, 25, 50_000));

        _budget.HomeLoanMonths(May).ShouldBe(before);
    }

    [Test]
    public void ARefundOnTheExtraPaymentsCountsAgainstThem()
    {
        Record(June, Paid(Extra, 5, 10, 20_000), Paid(Extra, 5, 10, 20_000, PaymentKind.Refund));

        _budget.HomeLoanMonths(June)[0].OwedAtEnd.Amount.ShouldBe(1_000_000m - (Repayment - 8_917.81m));
    }

    [Test]
    public void APaymentThatIsNotSortedAndOneOnAnotherLineDoNotCount()
    {
        CategoryId category = _budget.Lines.First().CategoryId;
        Line other = _budget.AddLine(
            new NewLine(category, "Levy", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        IReadOnlyList<HomeLoanMonth> before = _budget.HomeLoanMonths(June);

        Record(June, Paid(other.Id, 5, 10, 700), Payment.Record(_budget, new NewPayment(
            PaymentKind.ExpensePayment, new DateOnly(2027, 5, 10), Rand(900), Wilma, null, [new NewPaymentSplit(null, category, Rand(900))])).Value);

        _budget.HomeLoanMonths(June).ShouldBe(before);
    }

    [Test]
    public void AnExtraPaymentBringsTheNextRepaymentsDownAndAWithdrawalOfTheSameAmountBringsThemBack()
    {
        IReadOnlyList<HomeLoanMonth> before = _budget.HomeLoanMonths(May);
        decimal june = RepaymentIn(6);

        Record(May, Paid(Extra, 5, 10, 20_000));
        decimal lower = RepaymentIn(6);
        HomeLoanRepaymentChange change = _budget.HomeLoanRepaymentChangeSince(before, May).ShouldNotBeNull();
        HomeLoanWithdrawal withdrawal = _budget.AddHomeLoanWithdrawal(new DateOnly(2027, 5, 10), Rand(20_000), new DateOnly(2027, 5, 15)).Value;

        lower.ShouldBeInRange(june - 202m, june - 198m);
        change.Month.ShouldBe(June);
        change.After.Amount.ShouldBe(lower);
        RepaymentIn(6).ShouldBe(june);
        _budget.DomainEvents.OfType<HomeLoanWithdrawalAddedEvent>().ShouldHaveSingleItem().WithdrawalId.ShouldBe(withdrawal.Id);
        _budget.RemoveHomeLoanWithdrawal(withdrawal.Id, May).IsSuccess.ShouldBeTrue();
        RepaymentIn(6).ShouldBe(lower);
        _loan.Withdrawals.ShouldBeEmpty();
        _budget.DomainEvents.OfType<HomeLoanWithdrawalRemovedEvent>().ShouldHaveSingleItem().WithdrawalId.ShouldBe(withdrawal.Id);
        _budget.RemoveHomeLoanWithdrawal(withdrawal.Id, May).Error.ShouldBeOfType<HomeLoanWithdrawalNotFoundError>();
    }

    [Test]
    [Arguments(2027, 4, 30)]
    [Arguments(2027, 6, 16)]
    [Arguments(2028, 5, 10)]
    public void AWithdrawalsDateIsFromTheLoansFirstDayUpToToday(int year, int month, int day)
    {
        InvalidHomeLoanWithdrawalDateError error = _budget.AddHomeLoanWithdrawal(new DateOnly(year, month, day), Rand(100), new DateOnly(2027, 6, 15))
            .Error.ShouldBeOfType<InvalidHomeLoanWithdrawalDateError>();

        error.Message.ShouldBe("Give a date from 1 May 2027 to 15 June 2027.");
        _loan.Withdrawals.ShouldBeEmpty();
    }

    [Test]
    public void TheFirstDayTodayAndTheYearsLastDayTakeAWithdrawal()
    {
        _budget.HomeLoanWithdrawalDays(May).Value.ShouldBe((May, May));
        _budget.HomeLoanWithdrawalDays(new DateOnly(2028, 2, 3)).Value.ShouldBe((May, new DateOnly(2027, 12, 31)));
        _budget.AddHomeLoanWithdrawal(May, Rand(100), May).IsSuccess.ShouldBeTrue();
        _budget.HomeLoanWithdrawalDays(new DateOnly(2027, 4, 30)).Error.Message.ShouldBe("The home loan starts on 1 May 2027, so it can't have a withdrawal yet.");
    }

    [Test]
    public void AWithdrawalNeedsAnAmountAboveZeroAndALoan()
    {
        _budget.AddHomeLoanWithdrawal(May, Rand(0), May).Error.ShouldBeOfType<InvalidHomeLoanWithdrawalAmountError>();
        BudgetAggregate without = BudgetAggregate.Create(2027).Value;
        without.AddHomeLoanWithdrawal(May, Rand(100), May).Error.ShouldBeOfType<HomeLoanNotFoundError>();
        without.RemoveHomeLoanWithdrawal(HomeLoanWithdrawalId.NewId(), May).Error.ShouldBeOfType<HomeLoanNotFoundError>();
    }

    [Test]
    public void AnExtraPaymentTriedOutInAProposalPreviewsTheInterestAndTheRepayment()
    {
        decimal june = RepaymentIn(6);

        Proposal proposal = _budget.CreateProposal("Pay more").Value;
        _budget.StageOverride(proposal.Id, Extra, 5, Rand(20_000), May).IsSuccess.ShouldBeTrue();

        PlanPreview preview = _budget.Preview([proposal.Id], May).Value;

        Previewed(preview, _loan.InterestLineId, 5).ShouldBe(8_917.81m);
        (Previewed(preview, _loan.InterestLineId, 6) + Previewed(preview, _loan.CapitalLineId, 6)).ShouldBeInRange(june - 202m, june - 198m);
        RepaymentIn(6).ShouldBe(june);
        _budget.CommitProposal(proposal.Id, May).IsSuccess.ShouldBeTrue();
        RepaymentIn(6).ShouldBe(Previewed(preview, _loan.InterestLineId, 6) + Previewed(preview, _loan.CapitalLineId, 6));
    }

    private LineId Extra => _loan.ExtraPaymentsLineId!.Value;

    private void PlanExtra(int month, decimal amount) => _budget.Override(Extra, month, Rand(amount), May).IsSuccess.ShouldBeTrue();

    private void Record(DateOnly currentMonth, params Payment[] payments)
    {
        _budget.ReadHomeLoanPayments(payments);
        _budget.PlanHomeLoan(currentMonth);
    }

    private Payment Paid(LineId line, int month, int day, decimal amount, PaymentKind kind = PaymentKind.ExpensePayment) =>
        Payment.Record(_budget, new NewPayment(kind, new DateOnly(2027, month, day), Rand(amount), Wilma, null, [new NewPaymentSplit(line, null, Rand(amount))])).Value;

    private decimal OwedAtTheEndOf(int month, DateOnly currentMonth) => _budget.HomeLoanMonths(currentMonth).Single(m => m.Month.Month == month).OwedAtEnd.Amount;

    private decimal RepaymentIn(int month) => Planned(_loan.InterestLineId, month) + Planned(_loan.CapitalLineId, month);

    private decimal Planned(LineId lineId, int month) =>
        _budget.Lines.Single(l => l.Id == lineId).PlannedAmounts.Single(p => p.Month == month).Amount.Amount;

    private static decimal Previewed(PlanPreview preview, LineId lineId, int month) =>
        preview.Lines.Single(l => l.Id == lineId).Months[month - 1].Amount.Amount;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
