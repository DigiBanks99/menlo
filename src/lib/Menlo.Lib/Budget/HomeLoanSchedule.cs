using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// Works out a home loan month by month: the interest, the repayment, the capital, the extra payments and what is owed. It
/// is a pure function of what is owed, the months left, the interest rates and the amounts that are already known.
/// </summary>
/// <remarks>
/// The repayment is the fixed amount that pays off what is owed over the months left. It is worked out in the first month,
/// and again in the month after a rate or what is owed changed by something else than the repayment. In other months it
/// stays the same, to the cent. Interest is worked out per day, on a year of 365 days, also in a leap year. An extra payment
/// or a withdrawal with a date changes it from that day, and a planned extra payment counts at the end of its month.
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
    /// <param name="known">What is known of a month, such as an amount typed over it or an extra payment.</param>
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

            (decimal calculatedInterest, decimal stillOwed, decimal paidExtra, decimal withdrawn) = Days(balance, byDate, month, given.Movements ?? []);
            decimal interest = given.Interest?.Amount ?? calculatedInterest;
            bool nothingOwed = balance == 0m && stillOwed == 0m;
            bool clears = left == 1 || stillOwed + interest <= repayment;
            decimal due = nothingOwed ? 0m : clears ? stillOwed + interest : repayment;
            decimal calculatedCapital = nothingOwed ? 0m : due - interest;
            decimal capital = given.Capital?.Amount ?? given.Paid?.Amount - interest ?? calculatedCapital;
            decimal afterRepayment = Math.Max(0m, stillOwed - capital);
            decimal extraAtEnd = Math.Min(afterRepayment, given.ExtraAtEnd?.Amount ?? 0m);
            decimal atEnd = afterRepayment - extraAtEnd;

            schedule.Add(new HomeLoanMonth(
                month,
                Rand(balance),
                Rand(due),
                Rand(interest),
                Rand(calculatedInterest),
                Rand(capital),
                Rand(calculatedCapital),
                Rand(atEnd))
            {
                ExtraPayments = Rand(paidExtra + extraAtEnd),
                Withdrawals = Rand(withdrawn)
            });

            // Movements that cancel out leave the repayment as it is
            bool movementsCount = stillOwed != balance || (given.Movements is { Count: > 0 } && calculatedInterest != Days(balance, byDate, month, []).Interest);
            balanceMoved = capital != due - calculatedInterest || movementsCount || extraAtEnd != 0m;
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

    // Each day has its own rate and its own balance, so a rate, an extra payment or a withdrawal counts from its own day. An
    // extra payment stops at what is owed. Of what has the same date, what raises the balance counts first
    private static (decimal Interest, decimal StillOwed, decimal PaidExtra, decimal Withdrawn) Days(
        decimal owed,
        IReadOnlyList<HomeLoanRate> rates,
        DateOnly month,
        IReadOnlyCollection<HomeLoanMovement> movements)
    {
        ILookup<int, HomeLoanMovement> byDay = movements.OrderBy(movement => movement is HomeLoanExtraPayment { Amount.Amount: > 0m }).ToLookup(movement => movement.On.Day);
        decimal stillOwed = owed;
        decimal paidExtra = 0m;
        decimal withdrawn = 0m;
        decimal percentDays = 0m;
        for (int day = 1; day <= DateTime.DaysInMonth(month.Year, month.Month); day++)
        {
            foreach (HomeLoanMovement movement in byDay[day])
            {
                switch (movement)
                {
                    case HomeLoanExtraPayment extra:
                        decimal counts = Math.Min(stillOwed, extra.Amount.Amount);
                        stillOwed -= counts;
                        paidExtra += counts;
                        break;
                    case HomeLoanDrawing drawing:
                        stillOwed += drawing.Amount.Amount;
                        withdrawn += drawing.Amount.Amount;
                        break;
                }
            }

            percentDays += stillOwed * RateOn(rates, month.AddDays(day - 1));
        }

        return (ToCents(percentDays / 100m / DaysInYear), stillOwed, paidExtra, withdrawn);
    }

    private static decimal RateOn(IReadOnlyList<HomeLoanRate> rates, DateOnly date) =>
        rates.LastOrDefault(rate => rate.CountsFrom <= date)?.Percent
        ?? throw new ArgumentException($"No interest rate counts on {date:yyyy-MM-dd}.", nameof(rates));

    private static decimal ToCents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static Money Rand(decimal amount) => Money.Create(amount, PlanCalculator.Currency).Value;
}

/// <summary>
/// What is known of a month of the home loan. Everything that isn't known is worked out.
/// </summary>
/// <param name="Interest">The interest that counts, or <see langword="null"/> when what is worked out counts.</param>
/// <param name="Capital">The capital that counts, or <see langword="null"/> when what is worked out counts.</param>
/// <param name="Paid">What was paid on the interest and the capital together, or <see langword="null"/> when it isn't known.
/// Without a known capital, what is left of it after the interest is the capital.</param>
/// <param name="ExtraAtEnd">The extra payment that counts at the end of the month, or <see langword="null"/> for none.</param>
/// <param name="Movements">The extra payments and withdrawals with a date in the month, or <see langword="null"/> for none.</param>
public readonly record struct KnownHomeLoanAmounts(
    Money? Interest,
    Money? Capital,
    Money? Paid = null,
    Money? ExtraAtEnd = null,
    IReadOnlyCollection<HomeLoanMovement>? Movements = null);

/// <summary>
/// Something that changes what is owed on a day, apart from the repayment.
/// </summary>
/// <param name="On">The day it counts from.</param>
/// <param name="Amount">The amount.</param>
public abstract record HomeLoanMovement(DateOnly On, Money Amount);

/// <summary>
/// An extra payment, which lowers what is owed. One that was paid back is below zero, and raises it.
/// </summary>
/// <param name="On">The day it was paid.</param>
/// <param name="Amount">The amount.</param>
public sealed record HomeLoanExtraPayment(DateOnly On, Money Amount) : HomeLoanMovement(On, Amount);

/// <summary>
/// Money that was drawn from the loan, which raises what is owed.
/// </summary>
/// <param name="On">The day it was drawn.</param>
/// <param name="Amount">The amount, above zero.</param>
public sealed record HomeLoanDrawing(DateOnly On, Money Amount) : HomeLoanMovement(On, Amount);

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
/// <param name="OwedAtEnd">What is owed at the end of the month: what was owed at the start, less the capital and the extra
/// payments, plus the withdrawals.</param>
public sealed record HomeLoanMonth(
    DateOnly Month,
    Money OwedAtStart,
    Money Repayment,
    Money Interest,
    Money CalculatedInterest,
    Money Capital,
    Money CalculatedCapital,
    Money OwedAtEnd)
{
    /// <summary>Gets the extra payments that count in the month.</summary>
    public Money ExtraPayments { get; init; } = Money.Zero(PlanCalculator.Currency);

    /// <summary>Gets what was withdrawn in the month.</summary>
    public Money Withdrawals { get; init; } = Money.Zero(PlanCalculator.Currency);
}
