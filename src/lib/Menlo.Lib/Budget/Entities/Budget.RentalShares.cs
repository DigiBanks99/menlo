using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

public sealed partial class Budget
{
    /// <summary>
    /// Sets the share of an expense line that belongs to a rental unit, from a month onwards. It replaces the share
    /// already starting in that month, and stands until a later one replaces it. A share of 0 ends it. Planned
    /// amounts don't change: a rental share only says how much of the line the rental unit carries. Nothing changes
    /// when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="rentalUnitId">The rental unit the share belongs to.</param>
    /// <param name="fromMonth">The month, from 1 to 12, it starts in. It can't be before the current month.</param>
    /// <param name="percent">The percentage of the line, from 0 to 100.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="rentalUnits">The rental units, among those the share names, that exist. The budget can't tell, so
    /// the caller says.</param>
    /// <returns>The share, or why it was refused: the month isn't a month of the year or is frozen, the percentage
    /// isn't from 0 to 100 or would give the line's rental units more than all of it in a month, the budget has no
    /// such line, the line is income, or the rental unit doesn't exist.</returns>
    public Result<RentalShare, BudgetError> SetRentalShare(
        LineId lineId,
        RentalUnitId rentalUnitId,
        int fromMonth,
        decimal percent,
        DateOnly currentMonth,
        IReadOnlySet<RentalUnitId> rentalUnits)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (BudgetCalendar.StateOf(Year, fromMonth, currentMonth) == BudgetMonthState.Frozen)
        {
            return new RentalShareMonthFrozenError(fromMonth);
        }

        if (percent is < 0m or > RentalShare.MaxPercent)
        {
            return new InvalidRentalShareError("A rental share is from 0 to 100 percent of the line.");
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (line.Direction != LineDirection.Expense)
        {
            return new RentalShareNotExpenseError(lineId);
        }

        if (!rentalUnits.Contains(rentalUnitId))
        {
            return new RentalUnitNotFoundError(rentalUnitId);
        }

        if (!line.RentalSharesFit(rentalUnitId, fromMonth, percent, TriggerMonths))
        {
            return new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
        }

        line.SetRentalShare(rentalUnitId, fromMonth, percent);

        AddDomainEvent(new LineRentalShareSetEvent(Id, lineId, rentalUnitId, fromMonth, percent));

        return line.RentalShares.Single(share => share.RentalUnitId == rentalUnitId && share.FromMonth == fromMonth);
    }

    // The dated shares of a line with a proposal's on top: each starts in its month, or in the first open month when it
    // was staged earlier, replacing the unit's share that starts there. The later month wins, as it would at commit
    private static List<RentalShare> WithShares(IEnumerable<RentalShare> stored, IEnumerable<ProposalChange> changes, int firstOpenMonth)
    {
        List<RentalShare> dated = [.. stored];
        foreach (ProposalChange change in changes
            .Where(c => c.Kind == ProposalChangeKind.RentalShareChange)
            .OrderBy(c => c.Month)
            .ThenBy(c => c.Position))
        {
            int from = Math.Max(change.Month!.Value, firstOpenMonth);
            if (from <= PlanCalculator.MonthsInYear)
            {
                dated.RemoveAll(share => share.RentalUnitId == change.RentalUnitId && share.FromMonth == from);
                dated.Add(new RentalShare(change.RentalUnitId!.Value, from, change.Percent!.Value));
            }
        }

        return dated;
    }

    // Whether a line, of the plan or new in the proposal, would still have rental units carrying 100 percent or less of
    // it in every month from a month to December, with a proposal's shares on top and triggers in the months given
    private bool ProposedSharesFit(
        LineId lineId,
        IEnumerable<ProposalChange> changes,
        int firstOpenMonth,
        int fromMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        Line? line = _lines.Find(l => l.Id == lineId);

        return Line.Fits(
            WithShares(line?.RentalShares ?? [], changes, firstOpenMonth),
            WithTriggeredShares(line?.TriggeredRentalShares ?? [], changes),
            triggerMonths,
            fromMonth);
    }
}
