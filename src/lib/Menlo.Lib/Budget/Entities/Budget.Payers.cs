using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

public sealed partial class Budget
{
    /// <summary>
    /// Changes who pays for a line from a month onwards. The split replaces the one already starting in that month,
    /// and stands until a later one replaces it; earlier months keep who paid then. Planned amounts don't change.
    /// Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the split starts in. It can't be before the current month.</param>
    /// <param name="payers">The new payers, with whole percentage shares from 1 to 100 that add up to 100.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="members">The members, among the payers, who have signed in. The budget can't tell, so the caller
    /// says.</param>
    /// <returns>The line's payers from that month, or why it was refused: the month isn't a month of the year or is
    /// frozen, the payers are wrong, a payer isn't a member, or the budget has no such line.</returns>
    public Result<IReadOnlyList<Payer>, BudgetError> SetPayers(
        LineId lineId,
        int fromMonth,
        IReadOnlyList<Payer> payers,
        DateOnly currentMonth,
        IReadOnlySet<UserId> members)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (BudgetCalendar.StateOf(Year, fromMonth, currentMonth) == BudgetMonthState.Frozen)
        {
            return new PayerChangeMonthFrozenError(fromMonth);
        }

        if (PayersProblem(payers) is { } problem)
        {
            return new InvalidPayersError(problem);
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (payers.FirstOrDefault(payer => !members.Contains(payer.UserId)) is { } stranger)
        {
            return new PayerNotAMemberError(stranger.UserId);
        }

        line.SetPayersFrom(fromMonth, payers);

        AddDomainEvent(new LinePayersChangedEvent(Id, lineId, fromMonth));

        return line.PayersFor(fromMonth, TriggerMonths).ToList();
    }
}
