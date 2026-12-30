using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The home loan from one year to the next: next year's starts with what this one owes at the end of December.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Whether year copy carries the home loan: there is one, and something is still owed at the end of December.
    /// </summary>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    public bool CarriesHomeLoan(DateOnly currentMonth) => HomeLoan is { } loan && AtTheEndOfDecember(loan, currentMonth).Owed.Amount > 0m;

    /// <summary>
    /// Starts the home loan year copy made in next year's budget again, from what this year's loan now owes at the end of
    /// December, and plans its open months. One that was set up in next year's budget keeps what was typed.
    /// </summary>
    /// <param name="next">Next year's budget.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="interestRates">The household's interest rates, when this year's loan was set up with them, or
    /// <see langword="null"/> to keep the rates next year's loan has.</param>
    /// <returns>Whether next year's loan changed.</returns>
    public bool CarryHomeLoanTo(Budget next, DateOnly currentMonth, IReadOnlyCollection<Dated<InterestRate>>? interestRates = null)
    {
        if (next.Year != Year + 1)
        {
            throw new ArgumentException($"The budget of {next.Year} doesn't follow the one of {Year}.", nameof(next));
        }

        if (HomeLoan is not { } loan || next.HomeLoan is not { IsCarriedOver: true } carried)
        {
            return false;
        }

        (Money owed, int monthsLeft) = AtTheEndOfDecember(loan, currentMonth);
        if (!carried.Restart(owed, monthsLeft, interestRates is null ? null : NextYearsRates(loan, interestRates)))
        {
            return false;
        }

        next.Replan(next._lines.Find(line => line.Id == carried.InterestLineId)!, currentMonth);

        return true;
    }

    // What is owed at the end of December, and the months left after it. A loan that is typed over can still be owed after
    // its last month, and the next month then clears it
    private (Money Owed, int MonthsLeft) AtTheEndOfDecember(HomeLoan loan, DateOnly currentMonth)
    {
        IReadOnlyList<HomeLoanMonth> months = HomeLoanMonths(currentMonth);

        return (months.Count == 0 ? loan.Owed : months[^1].OwedAtEnd, Math.Max(1, loan.MonthsLeft - months.Count));
    }

    private bool CarriesWithHomeLoan(LineId lineId, DateOnly currentMonth) =>
        HomeLoan?.Uses(lineId) == true && CarriesHomeLoan(currentMonth);

    // Makes last year's loan in this new budget, on this budget's copies of its lines, and plans it with the lines that
    // follow it
    private void StartCarriedHomeLoan(
        Budget last,
        HomeLoan loan,
        IReadOnlyDictionary<LineId, Line> copies,
        DateOnly currentMonth,
        IReadOnlyCollection<Dated<InterestRate>> interestRates)
    {
        (Money owed, int monthsLeft) = last.AtTheEndOfDecember(loan, currentMonth);
        DateOnly january = new(Year, 1, 1);
        HomeLoan = HomeLoan.Create(
            Id,
            owed,
            january.AddMonths(-1),
            monthsLeft,
            last.NextYearsRates(loan, interestRates),
            Enum.GetValues<HomeLoanLineKind>()
                .Where(kind => loan.LineFor(kind) is not null)
                .ToDictionary(kind => kind, kind => copies[loan.LineFor(kind)!.Value].Id),
            isCarriedOver: true);

        Line interest = copies[loan.InterestLineId];
        interest.ClearTypedFrom(1);
        copies[loan.CapitalLineId].ClearTypedFrom(1);
        Replan(interest, january);
    }

    // The household's rates for next year. Where none of them counts on 1 January, the loan's own last rate comes first
    private List<HomeLoanRate> NextYearsRates(HomeLoan loan, IReadOnlyCollection<Dated<InterestRate>> interestRates)
    {
        DateOnly january = new(Year + 1, 1, 1);
        List<HomeLoanRate> rates = RatesFrom(interestRates, january.Year, january);

        return rates.Count > 0 && rates[0].CountsFrom <= january
            ? rates
            : [loan.Rates.Last(rate => rate.CountsFrom <= january), .. rates];
    }
}
