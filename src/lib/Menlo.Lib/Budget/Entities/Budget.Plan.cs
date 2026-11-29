using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's plan: dated changes committed to its lines, and the planned amounts worked out from them.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Commits amounts to lines from a month onwards: each becomes its line's dated change from that month, and every
    /// line committed is recalculated from the current month to December. A change replaces one that starts in the
    /// same month, and leaves earlier and later ones in place. Months before the current month are never written, and
    /// the lines' categories are marked set up. It is all or nothing: nothing changes when it is refused.
    /// </summary>
    /// <param name="fromMonth">The month, from 1 to 12, the amounts start in. It can't be before the current month.</param>
    /// <param name="amounts">The amount for each line, none twice.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What was written for each line, or why it was refused: the month isn't a month of the year or is
    /// frozen, an amount is below zero, a line is in it twice, or the budget has no such line.</returns>
    public Result<IReadOnlyList<CommittedLine>, BudgetError> Commit(
        int fromMonth,
        IReadOnlyList<LineAmount> amounts,
        DateOnly currentMonth)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (BudgetCalendar.StateOf(Year, fromMonth, currentMonth) == BudgetMonthState.Frozen)
        {
            return new CommitMonthFrozenError(fromMonth);
        }

        if (amounts.Select(a => a.LineId).Distinct().Count() != amounts.Count)
        {
            return new InvalidCommitError("A line can only be committed once at a time.");
        }

        if (amounts.Any(a => a.Amount.Amount < 0))
        {
            return new InvalidCommitError("An amount can't be below zero.");
        }

        List<(Line Line, Money Amount)> lines = [];
        foreach (LineAmount amount in amounts)
        {
            Line? line = _lines.Find(l => l.Id == amount.LineId);
            if (line is null)
            {
                return new LineNotFoundError(amount.LineId);
            }

            lines.Add((line, amount.Amount));
        }

        List<CommittedLine> committed = [];
        foreach ((Line line, Money amount) in lines)
        {
            line.SetBaseline(fromMonth, amount);
            committed.Add(new CommittedLine(line.Id, line.Replan(Year, currentMonth)));
            _categories.Find(c => c.Id == line.CategoryId)?.MarkSetUp();
        }

        AddDomainEvent(new PlanCommittedEvent(Id, fromMonth, committed.Select(c => c.LineId).ToList()));

        return committed;
    }
}
