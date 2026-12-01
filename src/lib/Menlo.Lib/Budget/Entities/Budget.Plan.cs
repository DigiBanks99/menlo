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

    /// <summary>
    /// Overrides one month of a line: the month plans the amount given instead of what the plan works out, and keeps
    /// the calculated amount beneath it. The override survives later recalculations, and overriding the month again
    /// replaces it. The line is recalculated from the current month to December. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="amount">The amount the month plans instead, not below zero.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What the month now plans, or why it was refused: the month isn't a month of the year or is frozen, the
    /// amount is below zero, or the budget has no such line.</returns>
    public Result<PlannedAmount, BudgetError> Override(LineId lineId, int month, Money amount, DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new OverrideMonthFrozenError(month);
        }

        if (amount.Amount < 0)
        {
            return new InvalidOverrideError();
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        line.SetOverride(month, amount);
        PlannedAmount planned = line.Replan(Year, currentMonth).Single(p => p.Month == month);

        AddDomainEvent(new LineOverriddenEvent(Id, lineId, month));

        return planned;
    }

    /// <summary>
    /// Removes the override on one month of a line, so the month plans what the plan works out again. The line is
    /// recalculated from the current month to December. Only the current month or a later one can change: an override
    /// on a frozen month stays. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What the month now plans, the calculated amount, or why it was refused: the month isn't a month of the
    /// year or is frozen, the budget has no such line, or the month has no override.</returns>
    public Result<PlannedAmount, BudgetError> RemoveOverride(LineId lineId, int month, DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new OverrideMonthFrozenError(month);
        }

        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (!line.RemoveOverride(month))
        {
            return new OverrideNotFoundError(lineId, month);
        }

        PlannedAmount planned = line.Replan(Year, currentMonth).Single(p => p.Month == month);

        AddDomainEvent(new LineOverrideRemovedEvent(Id, lineId, month));

        return planned;
    }
}
