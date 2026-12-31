using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The home loan and the household's interest rates: when one changes, the loan is planned again.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Gives the home loan the household's interest rates again and plans its interest and capital, with the lines that
    /// follow them, in the open months. What is owed is worked out again from the loan's first month, so a rate from a past
    /// date counts too, but a frozen month keeps what it planned. A loan year copy made also starts again from what last
    /// year's owes. When no rate counts on the loan's first day, the one it has for that day stays. Without any rate, and in
    /// a year that is over, nothing changes.
    /// </summary>
    /// <param name="interestRates">The household's interest rates, in any order.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="yearBefore">The budget of the year before, once it has the same rates.</param>
    /// <returns>The first open month that is planned at another repayment, or <see langword="null"/> when there is none. A
    /// month whose capital is typed over is planned as it was typed, so it is left out.</returns>
    public HomeLoanRepaymentChange? FollowInterestRates(
        IReadOnlyCollection<Dated<InterestRate>> interestRates,
        DateOnly currentMonth,
        Budget? yearBefore = null)
    {
        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        if (HomeLoan is not { } loan || interestRates.Count == 0 || firstOpenMonth > PlanCalculator.MonthsInYear)
        {
            return null;
        }

        IReadOnlyList<HomeLoanMonth> before = HomeLoanMonths(currentMonth);
        (Money owed, int monthsLeft) = loan.IsCarriedOver && yearBefore is { HomeLoan: { } last }
            ? yearBefore.AtTheEndOfDecember(last, currentMonth)
            : (loan.Owed, loan.MonthsLeft);
        if (!loan.Restart(owed, monthsLeft, RatesOrItsLast(loan, interestRates, Year, loan.FirstMonth)))
        {
            return null;
        }

        Replan(_lines.Find(line => line.Id == loan.InterestLineId)!, currentMonth);
        AddDomainEvent(new HomeLoanRatesChangedEvent(Id, loan.Id));

        return HomeLoanRepaymentChangeSince(before, currentMonth);
    }

    /// <summary>
    /// Compares the home loan with what it was before a change.
    /// </summary>
    /// <param name="before">What <see cref="HomeLoanMonths(DateOnly)"/> gave before it.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The first open month that is planned at another repayment, or <see langword="null"/> when there is none. A
    /// month whose capital is typed over is planned as it was typed, so it is left out.</returns>
    public HomeLoanRepaymentChange? HomeLoanRepaymentChangeSince(IReadOnlyList<HomeLoanMonth> before, DateOnly currentMonth)
    {
        if (HomeLoan is not { } loan)
        {
            return null;
        }

        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        IReadOnlyCollection<Override> typed = _lines.Find(line => line.Id == loan.CapitalLineId)!.Overrides;

        return before
            .Zip(HomeLoanMonths(currentMonth), (was, now) => new HomeLoanRepaymentChange(now.Month, was.Repayment, now.Repayment))
            .FirstOrDefault(change => change.Month.Month >= firstOpenMonth
                && change.Before != change.After
                && !typed.Any(month => month.Month == change.Month.Month));
    }

    // The household's rates for a loan in a year. Where none of them counts on its first day, the loan's own last rate for
    // that day comes first
    private static List<HomeLoanRate> RatesOrItsLast(
        HomeLoan loan,
        IEnumerable<Dated<InterestRate>> interestRates,
        int year,
        DateOnly firstMonth)
    {
        List<HomeLoanRate> rates = RatesFrom(interestRates, year, firstMonth);

        return rates.Count > 0 && rates[0].CountsFrom <= firstMonth
            ? rates
            : [loan.Rates.Last(rate => rate.CountsFrom <= firstMonth), .. rates];
    }
}
