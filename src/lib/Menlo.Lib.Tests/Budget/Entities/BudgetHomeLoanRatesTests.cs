using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// The home loan after an interest rate changed: R1 000 000 owed at the end of December 2026, 240 months left, at 10.50%
/// from January 2027.
/// </summary>
public sealed class BudgetHomeLoanRatesTests
{
    private const decimal Repayment = 9_983.80m;

    private static readonly UserId Wilma = UserId.NewId();
    private static readonly HashSet<UserId> Members = [Wilma];
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly April = new(2027, 4, 1);
    private static readonly DateOnly June = new(2027, 6, 1);
    private static readonly Dated<InterestRate> TenAndAHalf = Rate(January, 10.5m);

    [Test]
    public void ARateFromTheFirstOfAMonthPlansThatMonthAndLaterAtTheNewRepayment()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        decimal mayInterest = Planned(budget, loan.InterestLineId, 5);

        HomeLoanRepaymentChange change = budget.FollowInterestRates([TenAndAHalf, Rate(June, 10.25m)], January).ShouldNotBeNull();

        Enumerable.Range(1, 5).ShouldAllBe(month => Total(budget, loan, month) == Repayment);
        Planned(budget, loan.InterestLineId, 5).ShouldBe(mayInterest);
        Enumerable.Range(6, 7).ShouldAllBe(month => Total(budget, loan, month) == change.After.Amount);
        change.Month.ShouldBe(June);
        change.Before.Amount.ShouldBe(Repayment);
        change.After.Amount.ShouldBeInRange(9_810m, 9_825m);
        budget.DomainEvents.OfType<HomeLoanRatesChangedEvent>().ShouldHaveSingleItem().HomeLoanId.ShouldBe(loan.Id);
    }

    [Test]
    public void ARateFromTheMiddleOfAMonthCountsForItsOwnDaysAndPlansTheNextRepayment()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        decimal owed = budget.HomeLoanMonths(January)[5].OwedAtStart.Amount;

        HomeLoanRepaymentChange change = budget.FollowInterestRates([TenAndAHalf, Rate(new(2027, 6, 15), 10.25m)], January).ShouldNotBeNull();

        Planned(budget, loan.InterestLineId, 6).ShouldBe(decimal.Round(owed * ((14 * 10.5m) + (16 * 10.25m)) / 36_500m, 2, MidpointRounding.AwayFromZero));
        Total(budget, loan, 6).ShouldBe(Repayment);
        Total(budget, loan, 7).ShouldBe(change.After.Amount);
        change.Month.ShouldBe(new DateOnly(2027, 7, 1));
        change.After.Amount.ShouldBeLessThan(Repayment - 100m);
    }

    [Test]
    public void ARateFromAPastDateMovesWhatIsOwedAndWritesNoFrozenMonth()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        decimal[] frozen = [.. Frozen()];
        HomeLoanMonth marchBefore = budget.HomeLoanMonths(April)[2];

        HomeLoanRepaymentChange change = budget.FollowInterestRates([TenAndAHalf, Rate(new(2027, 2, 1), 10m)], April).ShouldNotBeNull();

        IReadOnlyList<HomeLoanMonth> months = budget.HomeLoanMonths(April);
        Frozen().ShouldBe(frozen);
        ItShouldCountTheLowerInterestAsPaidOffTheLoan();
        change.Month.ShouldBe(April);
        Total(budget, loan, 4).ShouldBe(change.After.Amount);
        Planned(budget, loan.InterestLineId, 4).ShouldBe(months[3].Interest.Amount);

        IEnumerable<decimal> Frozen() =>
            Enumerable.Range(1, 3).SelectMany(month => new[] { Planned(budget, loan.InterestLineId, month), Planned(budget, loan.CapitalLineId, month) });

        void ItShouldCountTheLowerInterestAsPaidOffTheLoan()
        {
            months[1].Interest.Amount.ShouldBe(decimal.Round(months[1].OwedAtStart.Amount * 28 * 10m / 36_500m, 2, MidpointRounding.AwayFromZero));
            months.Skip(1).Take(2).ShouldAllBe(month => month.Interest.Amount + month.Capital.Amount == Repayment);
            months[2].OwedAtEnd.Amount.ShouldBeLessThan(marchBefore.OwedAtEnd.Amount - 700m);
        }
    }

    [Test]
    public void AFrozenMonthThatWasTypedOverCountsAsItWasTyped()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        budget.Override(loan.CapitalLineId, 2, Rand(50_000), January).IsSuccess.ShouldBeTrue();
        budget.Override(loan.InterestLineId, 3, Rand(8_000), January).IsSuccess.ShouldBeTrue();

        budget.FollowInterestRates([Rate(January, 10m)], April).ShouldNotBeNull();

        IReadOnlyList<HomeLoanMonth> months = budget.HomeLoanMonths(April);
        months[1].Capital.Amount.ShouldBe(50_000m);
        months[2].Interest.Amount.ShouldBe(8_000m);
        months[2].Capital.Amount.ShouldBe(Planned(budget, loan.CapitalLineId, 3));
    }

    [Test]
    public void AMonthWhoseCapitalIsTypedOverIsNotTheOneThatChanges()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);
        budget.Override(loan.CapitalLineId, 6, Rand(5_000), January).IsSuccess.ShouldBeTrue();

        HomeLoanRepaymentChange change = budget.FollowInterestRates([TenAndAHalf, Rate(June, 10.25m)], January).ShouldNotBeNull();

        change.Month.ShouldBe(new DateOnly(2027, 7, 1));
        Planned(budget, loan.CapitalLineId, 6).ShouldBe(5_000m);
    }

    [Test]
    public void WithoutAnyRateTheLoanKeepsItsPlan()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);

        budget.FollowInterestRates([], January).ShouldBeNull();

        loan.Rates.ShouldHaveSingleItem().Percent.ShouldBe(10.5m);
        Total(budget, loan, 12).ShouldBe(Repayment);
    }

    [Test]
    public void WhenNoRateCountsOnItsFirstDayTheLoanKeepsTheOneItHad()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);

        budget.FollowInterestRates([Rate(June, 9m)], January).ShouldNotBeNull().Month.ShouldBe(June);

        loan.Rates.Select(rate => (rate.CountsFrom, rate.Percent)).ShouldBe([(January, 10.5m), (June, 9m)]);
    }

    [Test]
    public void TheSameRatesARateForNextYearAndAYearThatIsOverChangeNothing()
    {
        BudgetAggregate budget = NewBudget(out HomeLoan loan);

        budget.FollowInterestRates([TenAndAHalf, Rate(new(2028, 1, 1), 9m)], January).ShouldBeNull();
        budget.FollowInterestRates([Rate(January, 9m)], new DateOnly(2028, 1, 1)).ShouldBeNull();
        BudgetAggregate.Create(2027).Value.FollowInterestRates([Rate(January, 9m)], January).ShouldBeNull();

        loan.Rates.ShouldHaveSingleItem().Percent.ShouldBe(10.5m);
        budget.DomainEvents.OfType<HomeLoanRatesChangedEvent>().ShouldBeEmpty();
    }

    [Test]
    public void NextYearsCopyStartsFromWhatThisYearNowOwesAtTheNewRate()
    {
        BudgetAggregate budget = NewBudget(out _);
        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January, interestRates: [TenAndAHalf]).Value;
        decimal owed = next.HomeLoan!.Owed.Amount;
        Dated<InterestRate>[] rates = [TenAndAHalf, Rate(June, 10.25m)];

        budget.FollowInterestRates(rates, January).ShouldNotBeNull();
        HomeLoanRepaymentChange change = next.FollowInterestRates(rates, January, budget).ShouldNotBeNull();

        change.Month.ShouldBe(new DateOnly(2028, 1, 1));
        next.HomeLoan.Owed.ShouldBe(budget.HomeLoanMonths(January)[^1].OwedAtEnd);
        next.HomeLoan.Owed.Amount.ShouldNotBe(owed);
        next.HomeLoan.Rates.ShouldHaveSingleItem().Percent.ShouldBe(10.25m);
        Total(next, next.HomeLoan, 1).ShouldBe(change.After.Amount);
    }

    [Test]
    public void NextYearsLoanFollowsTheRateWithoutALoanInThisYear()
    {
        BudgetAggregate budget = NewBudget(out _);
        BudgetAggregate next = budget.CopyToNextYear(currentMonth: January, interestRates: [TenAndAHalf]).Value;
        Money owed = next.HomeLoan!.Owed;
        budget.RemoveHomeLoan(January).IsSuccess.ShouldBeTrue();

        next.FollowInterestRates([Rate(June, 10.25m)], January, budget).ShouldNotBeNull();

        next.HomeLoan.Owed.ShouldBe(owed);
        next.HomeLoan.Rates.ShouldHaveSingleItem().Percent.ShouldBe(10.25m);
    }

    private static BudgetAggregate NewBudget(out HomeLoan loan)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        loan = budget.SetUpHomeLoan(
            new HomeLoanSetup(
                Rand(1_000_000), new DateOnly(2026, 12, 1), 240, [TenAndAHalf], new NewHomeLoanLine(), new NewHomeLoanLine(), null, null, null, null, [new Payer(Wilma, 100)]),
            Members,
            January).Value;
        return budget;
    }

    private static Dated<InterestRate> Rate(DateOnly countsFrom, decimal percent) => new(InterestRate.Create(percent).Value, countsFrom);

    private static decimal Total(BudgetAggregate budget, HomeLoan loan, int month) =>
        Planned(budget, loan.InterestLineId, month) + Planned(budget, loan.CapitalLineId, month);

    private static decimal Planned(BudgetAggregate budget, LineId lineId, int month) =>
        budget.Lines.Single(line => line.Id == lineId).PlannedAmounts.Single(planned => planned.Month == month).Amount.Amount;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
