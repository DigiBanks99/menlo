using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a trigger changes on a line besides its amount: who pays, and a rental unit's share. Each starts in its
/// trigger's month and moves with the trigger. Months before the current month keep what they were planned with, so
/// adding, removing or moving an effect never changes who paid or a unit's share in one of them.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Adds a triggered who-pays change to a line: a whole split that starts in the trigger's month and stands until a
    /// later change starts. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="triggerId">The trigger whose month the split starts in.</param>
    /// <param name="payers">The payers, with whole percentage shares from 1 to 100 that add up to 100.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="members">The members, among the payers, who have signed in. The budget can't tell, so the caller
    /// says.</param>
    /// <returns>The change, or why it was refused: the budget has no such line or trigger, the payers are wrong, or a
    /// payer isn't a member.</returns>
    public Result<TriggeredPayerChange, BudgetError> AddTriggeredPayers(
        LineId lineId,
        TriggerId triggerId,
        IReadOnlyList<Payer> payers,
        DateOnly currentMonth,
        IReadOnlySet<UserId> members)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (!_triggers.Exists(t => t.Id == triggerId))
        {
            return new TriggerNotFoundError(triggerId);
        }

        if (PayersProblem(payers) is { } problem)
        {
            return new InvalidPayersError(problem);
        }

        if (payers.FirstOrDefault(payer => !members.Contains(payer.UserId)) is { } stranger)
        {
            return new PayerNotAMemberError(stranger.UserId);
        }

        IReadOnlyDictionary<TriggerId, int> triggerMonths = TriggerMonths;
        Line.FrozenMonths frozen = line.Freeze(Year, currentMonth, triggerMonths);
        TriggeredPayerChange added = line.AddTriggeredPayers(triggerId, payers);
        line.KeepFrozen(frozen, triggerMonths);

        AddDomainEvent(new LineTriggeredPayersAddedEvent(Id, lineId, added.Id, triggerId));

        return added;
    }

    /// <summary>
    /// Removes a triggered who-pays change from a line. Months before the current month keep who paid.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="effectId">The triggered who-pays change.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the budget has no such line, or the line no such change.</returns>
    public UnitResult<BudgetError> RemoveTriggeredPayers(LineId lineId, TriggeredPayerChangeId effectId, DateOnly currentMonth)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        TriggeredPayerChange? effect = line.TriggeredPayerChanges.FirstOrDefault(c => c.Id == effectId);
        if (effect is null)
        {
            return new TriggerEffectNotFoundError(effectId.Value);
        }

        IReadOnlyDictionary<TriggerId, int> triggerMonths = TriggerMonths;
        Line.FrozenMonths frozen = line.Freeze(Year, currentMonth, triggerMonths);
        line.RemoveTriggeredPayers(effectId);
        line.KeepFrozen(frozen, triggerMonths);

        TakeOutSpentRemovals();
        AddDomainEvent(new LineTriggeredPayersRemovedEvent(Id, lineId, effectId, effect.TriggerId));

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Adds a triggered rental share to an expense line: a rental unit's percentage of the line, from the trigger's
    /// month until a later share for the unit starts. A share of 0 ends the unit's share. Nothing changes when it is
    /// refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="triggerId">The trigger whose month the share starts in.</param>
    /// <param name="rentalUnitId">The rental unit the share belongs to.</param>
    /// <param name="percent">The percentage of the line, from 0 to 100.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="rentalUnits">The rental units, among those the share names, that exist. The budget can't tell, so
    /// the caller says.</param>
    /// <returns>The share, or why it was refused: the percentage isn't from 0 to 100 or would give the line's rental
    /// units more than all of it in a month, the budget has no such line or trigger, the line is income, or the
    /// rental unit doesn't exist.</returns>
    public Result<TriggeredRentalShare, BudgetError> AddTriggeredRentalShare(
        LineId lineId,
        TriggerId triggerId,
        RentalUnitId rentalUnitId,
        decimal percent,
        DateOnly currentMonth,
        IReadOnlySet<RentalUnitId> rentalUnits)
    {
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

        if (!_triggers.Exists(t => t.Id == triggerId))
        {
            return new TriggerNotFoundError(triggerId);
        }

        IReadOnlyDictionary<TriggerId, int> triggerMonths = TriggerMonths;
        if (!line.TriggeredRentalShareFits(triggerId, rentalUnitId, percent, triggerMonths, BudgetCalendar.FirstOpenMonth(Year, currentMonth)))
        {
            return new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
        }

        Line.FrozenMonths frozen = line.Freeze(Year, currentMonth, triggerMonths);
        TriggeredRentalShare added = line.AddTriggeredRentalShare(triggerId, rentalUnitId, percent);
        line.KeepFrozen(frozen, triggerMonths);

        AddDomainEvent(new LineTriggeredRentalShareAddedEvent(Id, lineId, added.Id, triggerId));

        return added;
    }

    /// <summary>
    /// Removes a triggered rental share from a line. Months before the current month keep each unit's share.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="effectId">The triggered rental share.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the budget has no such line, or the line no such share.</returns>
    public UnitResult<BudgetError> RemoveTriggeredRentalShare(LineId lineId, TriggeredRentalShareId effectId, DateOnly currentMonth)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        TriggeredRentalShare? effect = line.TriggeredRentalShares.FirstOrDefault(s => s.Id == effectId);
        if (effect is null)
        {
            return new TriggerEffectNotFoundError(effectId.Value);
        }

        IReadOnlyDictionary<TriggerId, int> triggerMonths = TriggerMonths;
        Line.FrozenMonths frozen = line.Freeze(Year, currentMonth, triggerMonths);
        line.RemoveTriggeredRentalShare(effectId);
        line.KeepFrozen(frozen, triggerMonths);

        TakeOutSpentRemovals();
        AddDomainEvent(new LineTriggeredRentalShareRemovedEvent(Id, lineId, effectId, effect.TriggerId));

        return UnitResult.Success<BudgetError>();
    }
}
