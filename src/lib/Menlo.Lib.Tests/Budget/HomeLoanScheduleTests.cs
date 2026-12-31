using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The home loan's months, with the example amounts of the Requirement.
/// </summary>
public sealed class HomeLoanScheduleTests
{
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly HomeLoanRate TenAndAHalf = new(new DateOnly(2026, 1, 1), 10.5m);

    [Test]
    [Arguments(1_000_000, 10.50, 9_983.80)]
    [Arguments(1_000_000, 10.25, 9_816.43)]
    [Arguments(980_000, 10.50, 9_784.12)]
    public void TheRepaymentPaysOffWhatIsOwedOverTheMonthsLeft(decimal owed, decimal percent, decimal repayment)
    {
        HomeLoanMonth month = Calculate(owed, 240, [new HomeLoanRate(January, percent)], January, 1).Single();

        month.Repayment.Amount.ShouldBe(repayment);
        month.Capital.Amount.ShouldBe(repayment - month.Interest.Amount);
        month.OwedAtEnd.Amount.ShouldBe(owed - month.Capital.Amount);
    }

    [Test]
    [Arguments(2027, 2, 8_054.79)]
    [Arguments(2028, 2, 8_342.47)]
    [Arguments(2027, 4, 8_630.14)]
    [Arguments(2027, 1, 8_917.81)]
    [Arguments(2028, 1, 8_917.81)]
    public void InterestIsForTheDaysOfTheMonthOnAYearOf365Days(int year, int month, decimal interest) =>
        Calculate(1_000_000m, 240, [TenAndAHalf], new DateOnly(year, month, 1), 1).Single().Interest.Amount.ShouldBe(interest);

    [Test]
    public void ARateFromTheMiddleOfAMonthCountsForItsOwnDaysAndPlansTheNextRepayment()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(
            1_000_000m, 240, [new HomeLoanRate(new DateOnly(2027, 6, 15), 10.25m), TenAndAHalf], new DateOnly(2027, 6, 1), 3);

        months[0].Interest.Amount.ShouldBe(8_520.55m);
        months[0].Repayment.Amount.ShouldBe(9_983.80m);
        months[1].Repayment.Amount.ShouldBeLessThan(9_830m);
        months[2].Repayment.ShouldBe(months[1].Repayment);
    }

    [Test]
    public void ARateFromTheFirstOfAMonthPlansThatMonthsRepayment()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(
            1_000_000m, 240, [TenAndAHalf, new HomeLoanRate(new DateOnly(2027, 2, 1), 10.25m)], January, 2);

        months[0].Repayment.Amount.ShouldBe(9_983.80m);
        months[1].Repayment.Amount.ShouldBeLessThan(9_830m);
    }

    [Test]
    public void TheRepaymentStaysTheSameToTheCentWhileNothingChanges() =>
        Calculate(1_000_000m, 240, [TenAndAHalf], January, 12).ShouldAllBe(month => month.Repayment.Amount == 9_983.80m);

    [Test]
    public void EachMonthStartsWithWhatTheOneBeforeItEndedWith()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(1_000_000m, 240, [TenAndAHalf], January, 12);

        months.Skip(1).Select(month => month.OwedAtStart).ShouldBe(months.SkipLast(1).Select(month => month.OwedAtEnd));
        months.Select(month => month.Month.Month).ShouldBe(Enumerable.Range(1, 12));
    }

    [Test]
    public void TheLastMonthClearsTheLoanAndTheMonthsAfterItAreZero()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(10_000m, 3, [TenAndAHalf], January, 6);

        months[2].OwedAtEnd.Amount.ShouldBe(0m);
        months[2].Capital.ShouldBe(months[2].OwedAtStart);
        months[2].Repayment.Amount.ShouldBe(months[2].OwedAtStart.Amount + months[2].Interest.Amount);
        months.Skip(3).ShouldAllBe(month => month.Repayment.Amount == 0m && month.Interest.Amount == 0m && month.Capital.Amount == 0m);
    }

    [Test]
    public void AWholeLoanIsPaidOffInItsLastMonth()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(1_000_000m, 240, [TenAndAHalf], January, 241);

        months[238].OwedAtEnd.Amount.ShouldBeGreaterThan(0m);
        months[239].OwedAtEnd.Amount.ShouldBe(0m);
        months.Sum(month => month.Capital.Amount).ShouldBe(1_000_000m);
    }

    [Test]
    public void ARateOfZeroSplitsWhatIsOwedOverTheMonths()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(1_200m, 12, [new HomeLoanRate(January, 0m)], January, 12);

        months.ShouldAllBe(month => month.Repayment.Amount == 100m && month.Interest.Amount == 0m);
        months[11].OwedAtEnd.Amount.ShouldBe(0m);
    }

    [Test]
    public void CapitalTypedOverAMonthLowersWhatIsOwedAndTheNextRepayment()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(
            1_000_000m, 241, [TenAndAHalf], January, 3, month => new KnownHomeLoanAmounts(null, month == January ? Rand(20_000m) : null));

        months[0].CalculatedCapital.ShouldBe(Rand(months[0].Repayment.Amount - 8_917.81m));
        months[0].OwedAtEnd.Amount.ShouldBe(980_000m);
        months[1].Repayment.Amount.ShouldBe(9_784.12m);
        months[2].Repayment.Amount.ShouldBe(9_784.12m);
    }

    [Test]
    public void InterestTypedOverAMonthLeavesTheRestOfTheRepaymentForCapital()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(
            1_000_000m, 240, [TenAndAHalf], January, 2, month => new KnownHomeLoanAmounts(month == January ? Rand(8_000m) : null, null));

        months[0].CalculatedInterest.Amount.ShouldBe(8_917.81m);
        months[0].Capital.Amount.ShouldBe(1_983.80m);
        months[1].OwedAtStart.Amount.ShouldBe(998_016.20m);
        months[1].Repayment.Amount.ShouldBeLessThan(9_983.80m);
    }

    [Test]
    public void AmountsKnownAsTheyWereWorkedOutChangeNothing()
    {
        IReadOnlyList<HomeLoanMonth> before = Calculate(1_000_000m, 240, [TenAndAHalf], January, 12);

        Calculate(1_000_000m, 240, [TenAndAHalf], January, 12, month => new KnownHomeLoanAmounts(before[month.Month - 1].Interest, before[month.Month - 1].Capital))
            .ShouldBe(before);
    }

    [Test]
    public void WhatIsStillOwedAfterTheLastMonthIsClearedInTheNext()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(
            1_000m, 1, [TenAndAHalf], January, 3, month => new KnownHomeLoanAmounts(null, month == January ? Rand(400m) : null));

        months[1].OwedAtStart.Amount.ShouldBe(600m);
        months[1].Capital.Amount.ShouldBe(600m);
        months[2].Repayment.Amount.ShouldBe(0m);
    }

    [Test]
    public void MoreCapitalThanIsOwedEndsTheLoanAtZero() =>
        Calculate(1_000m, 12, [TenAndAHalf], January, 2, _ => new KnownHomeLoanAmounts(null, Rand(5_000m)))[0].OwedAtEnd.Amount.ShouldBe(0m);

    [Test]
    public void AMonthWithoutARateCannotBeWorkedOut() =>
        Should.Throw<ArgumentException>(() => Calculate(1_000m, 12, [new HomeLoanRate(new DateOnly(2027, 1, 2), 10m)], January, 1));

    [Test]
    public void AnExtraPaymentLowersTheRepaymentsAfterItsMonthAndTheMonthsLeftStay()
    {
        IReadOnlyList<HomeLoanMonth> plain = Calculate(1_000_000m, 241, [TenAndAHalf], January, 241);
        IReadOnlyList<HomeLoanMonth> months = Calculate(1_000_000m, 241, [TenAndAHalf], January, 241, On(new HomeLoanExtraPayment(January.AddDays(9), Rand(20_000m))));

        months[0].ShouldSatisfyAllConditions(
            m => m.Repayment.ShouldBe(plain[0].Repayment),
            m => m.CalculatedInterest.Amount.ShouldBe(8_917.81m - 126.58m),
            m => m.ExtraPayments.Amount.ShouldBe(20_000m),
            m => m.OwedAtEnd.Amount.ShouldBe(980_000m - m.Capital.Amount));
        months[1].Repayment.Amount.ShouldBeLessThan(plain[1].Repayment.Amount - 190m);
        months[239].OwedAtEnd.Amount.ShouldBeGreaterThan(0m);
        months[240].OwedAtEnd.Amount.ShouldBe(0m);
    }

    [Test]
    public void AWithdrawalOfTheSameAmountOnTheSameDayBringsTheRepaymentBack()
    {
        IReadOnlyList<HomeLoanMonth> plain = Calculate(1_000_000m, 240, [TenAndAHalf], January, 12);

        IReadOnlyList<HomeLoanMonth> months = Calculate(1_000_000m, 240, [TenAndAHalf], January, 12, On(
            new HomeLoanExtraPayment(January.AddDays(9), Rand(20_000m)),
            new HomeLoanDrawing(January.AddDays(9), Rand(20_000m))));

        months.Select(m => m.Repayment.Amount).ShouldBe(plain.Select(m => m.Repayment.Amount));
        months.Select(m => m.OwedAtEnd.Amount).ShouldBe(plain.Select(m => m.OwedAtEnd.Amount));
    }

    [Test]
    public void AWithdrawalCountsFromItsOwnDay()
    {
        HomeLoanMonth month = Calculate(980_000m, 240, [TenAndAHalf], January, 1, On(new HomeLoanDrawing(January.AddDays(9), Rand(20_000m)))).Single();

        month.CalculatedInterest.Amount.ShouldBe(8_917.81m - 51.78m);
        month.Withdrawals.Amount.ShouldBe(20_000m);
        month.OwedAtEnd.Amount.ShouldBe(1_000_000m - month.Capital.Amount);
    }

    [Test]
    public void AnExtraPaymentAtTheEndOfAMonthLeavesItsInterestAlone()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(
            1_000_000m, 240, [TenAndAHalf], January, 2, month => new KnownHomeLoanAmounts(null, null, null, month == January ? Rand(20_000m) : null));

        months[0].CalculatedInterest.Amount.ShouldBe(8_917.81m);
        months[1].OwedAtStart.Amount.ShouldBe(978_934.01m);
        months[1].Repayment.Amount.ShouldBeLessThan(months[0].Repayment.Amount);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AnExtraPaymentOfMoreThanIsOwedStopsAtZero(bool atTheEnd)
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(100_000m, 240, [TenAndAHalf], January, 3, month =>
            month != January ? new KnownHomeLoanAmounts(null, null)
            : atTheEnd ? new KnownHomeLoanAmounts(null, null, null, Rand(150_000m))
            : new KnownHomeLoanAmounts(null, null, Movements: [new HomeLoanExtraPayment(January.AddDays(9), Rand(150_000m))]));

        months.ShouldAllBe(m => m.OwedAtEnd.Amount == 0m);
        months.Skip(1).ShouldAllBe(m => m.Repayment.Amount == 0m && m.Interest.Amount == 0m && m.Capital.Amount == 0m);
        months[0].ExtraPayments.Amount.ShouldBeLessThanOrEqualTo(100_000m);
    }

    [Test]
    public void ARepaymentThatDiffersFromThePlanDiffersInCapital()
    {
        IReadOnlyList<HomeLoanMonth> months = Calculate(
            1_000_000m, 240, [TenAndAHalf], January, 2, month => new KnownHomeLoanAmounts(null, null, month == January ? Rand(12_000m) : null));

        months[0].Interest.Amount.ShouldBe(8_917.81m);
        months[0].Capital.Amount.ShouldBe(3_082.19m);
        months[1].OwedAtStart.Amount.ShouldBe(996_917.81m);
        months[1].Repayment.Amount.ShouldBeLessThan(months[0].Repayment.Amount);
    }

    private static Func<DateOnly, KnownHomeLoanAmounts> On(params HomeLoanMovement[] movements) =>
        month => new KnownHomeLoanAmounts(null, null, Movements: [.. movements.Where(m => m.On.Year == month.Year && m.On.Month == month.Month)]);

    private static IReadOnlyList<HomeLoanMonth> Calculate(
        decimal owed,
        int monthsLeft,
        IReadOnlyCollection<HomeLoanRate> rates,
        DateOnly firstMonth,
        int months,
        Func<DateOnly, KnownHomeLoanAmounts>? known = null) =>
        HomeLoanSchedule.Calculate(Rand(owed), monthsLeft, rates, firstMonth, months, known);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
