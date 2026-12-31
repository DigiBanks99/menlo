using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// Works out a home loan month by month: the interest, the repayment, the capital and what is owed. It is a pure function
/// of what is owed, the months left, the interest rates and the amounts that are already known.
/// </summary>
/// <remarks>
/// The repayment is the fixed amount that pays off what is owed over the months left. It is worked out in the first month,
/// and again in the month after a rate or what is owed changed by something else than the repayment. In other months it
/// stays the same, to the cent. Interest is worked out per day, on a year of 365 days, also in a leap year.
/// </remarks>
public static class HomeLoanSchedule
{
    private const int MonthsInYear = 12;
    private const int DaysInYear = 365;

    /// <summary>
    /// Works out a run of months.
    /// </summary>
    /// <param name="owed">What is owed at the start of the first month.</param>
    /// <param name="monthsLeft">The months left, the first month included. At least 1.</param>
    /// <param name="rates">The interest rates, in any order. One of them counts on the first day of the first month.</param>
    /// <param name="firstMonth">The first month, as its first day.</param>
    /// <param name="months">How many months to work out.</param>
    /// <param name="known">The interest and capital that count in a month in place of what is worked out, such as an amount
    /// typed over it.</param>
    /// <returns>The months, the first one first.</returns>
    public static IReadOnlyList<HomeLoanMonth> Calculate(
        Money owed,
        int monthsLeft,
        IReadOnlyCollection<HomeLoanRate> rates,
        DateOnly firstMonth,
        int months,
        Func<DateOnly, KnownHomeLoanAmounts>? known = null)
    {
        List<HomeLoanRate> byDate = [.. rates.OrderBy(rate => rate.CountsFrom)];
        List<HomeLoanMonth> schedule = [];
        decimal balance = owed.Amount;
        decimal repayment = 0m;
        decimal? repaymentRate = null;
        bool balanceMoved = true;

        for (int index = 0; index < months; index++)
        {
            DateOnly month = firstMonth.AddMonths(index);
            KnownHomeLoanAmounts given = known?.Invoke(month) ?? new KnownHomeLoanAmounts(null, null);

            // A month can be typed over so that something is still owed after the last one. The next month then clears it
            int left = Math.Max(1, monthsLeft - index);
            decimal rate = RateOn(byDate, month);
            if (balanceMoved || rate != repaymentRate)
            {
                repayment = Repayment(balance, rate, left);
                repaymentRate = rate;
            }

            decimal calculatedInterest = Interest(balance, byDate, month);
            decimal interest = given.Interest?.Amount ?? calculatedInterest;
            bool clears = left == 1 || balance + interest <= repayment;
            decimal due = balance == 0m ? 0m : clears ? balance + interest : repayment;
            decimal calculatedCapital = balance == 0m ? 0m : due - interest;
            decimal capital = given.Capital?.Amount ?? given.Paid?.Amount - interest ?? calculatedCapital;
            decimal atEnd = Math.Max(0m, balance - capital);

            schedule.Add(new HomeLoanMonth(
                month,
                Rand(balance),
                Rand(due),
                Rand(interest),
                Rand(calculatedInterest),
                Rand(capital),
                Rand(calculatedCapital),
                Rand(atEnd)));

            balanceMoved = capital != due - calculatedInterest;
            balance = atEnd;
        }

        return schedule;
    }

    // owed × i ÷ (1 − (1 + i)^−n), with the power by repeated multiplication, so no money passes through floating point
    private static decimal Repayment(decimal owed, decimal percent, int monthsLeft)
    {
        decimal monthly = percent / 100m / MonthsInYear;
        if (monthly == 0m)
        {
            return ToCents(owed / monthsLeft);
        }

        decimal growth = 1m;
        for (int month = 0; month < monthsLeft; month++)
        {
            growth *= 1m + monthly;
        }

        return ToCents(owed * monthly / (1m - (1m / growth)));
    }

    // Each day has its own rate, so a rate that counts from the middle of the month counts for its own days
    private static decimal Interest(decimal owed, IReadOnlyList<HomeLoanRate> rates, DateOnly month)
    {
        decimal percentDays = Enumerable.Range(0, DateTime.DaysInMonth(month.Year, month.Month)).Sum(day => RateOn(rates, month.AddDays(day)));

        return ToCents(owed * percentDays / 100m / DaysInYear);
    }

    private static decimal RateOn(IReadOnlyList<HomeLoanRate> rates, DateOnly date) =>
        rates.LastOrDefault(rate => rate.CountsFrom <= date)?.Percent
        ?? throw new ArgumentException($"No interest rate counts on {date:yyyy-MM-dd}.", nameof(rates));

    private static decimal ToCents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static Money Rand(decimal amount) => Money.Create(amount, PlanCalculator.Currency).Value;
}

/// <summary>
/// The amounts of a month that count in place of what the home loan works out.
/// </summary>
/// <param name="Interest">The interest, or <see langword="null"/> when what is worked out counts.</param>
/// <param name="Capital">The capital, or <see langword="null"/> when what is worked out counts.</param>
/// <param name="Paid">What was paid, or <see langword="null"/> when it isn't known. Without a known capital, what is left
/// of it after the interest is the capital.</param>
public readonly record struct KnownHomeLoanAmounts(Money? Interest, Money? Capital, Money? Paid = null);

/// <summary>
/// One month of a home loan.
/// </summary>
/// <param name="Month">The month, as its first day.</param>
/// <param name="OwedAtStart">What is owed at the start of the month.</param>
/// <param name="Repayment">The repayment that is worked out for the month: R0 once nothing is owed.</param>
/// <param name="Interest">The interest that counts: what is worked out, or the amount known for the month.</param>
/// <param name="CalculatedInterest">The interest that is worked out.</param>
/// <param name="Capital">The capital that counts: what is worked out, the amount known for the month, or what was paid less
/// the interest.</param>
/// <param name="CalculatedCapital">The capital that is worked out: the repayment less the interest that counts.</param>
/// <param name="OwedAtEnd">What is owed at the end of the month: what was owed at the start, less the capital.</param>
public sealed record HomeLoanMonth(
    DateOnly Month,
    Money OwedAtStart,
    Money Repayment,
    Money Interest,
    Money CalculatedInterest,
    Money Capital,
    Money CalculatedCapital,
    Money OwedAtEnd);
