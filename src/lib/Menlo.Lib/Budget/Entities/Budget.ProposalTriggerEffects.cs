using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Who pays and rental shares that follow a trigger, staged into a budget's proposals. The trigger is one of the budget or
/// a new one of the same proposal, and the plan stays as it is until the proposal is committed.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Stages who pays for a line from a trigger's month onwards, as <see cref="AddTriggeredPayers"/> would add it at
    /// commit. A line can have several, and of two that start in the same month the later staged wins.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, of the budget or new in the proposal.</param>
    /// <param name="triggerId">The trigger, of the budget or new in the proposal.</param>
    /// <param name="payers">The payers, with whole percentage shares from 1 to 100 that add up to 100.</param>
    /// <param name="members">The members, among the payers, who have signed in. The budget can't tell, so the caller
    /// says.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, or the reasons
    /// <see cref="AddTriggeredPayers"/> gives.</returns>
    public Result<ProposalChange, BudgetError> StageTriggeredPayers(
        ProposalId proposalId,
        LineId lineId,
        TriggerId triggerId,
        IReadOnlyList<Payer> payers,
        IReadOnlySet<UserId> members) =>
        StageChecked(proposalId, changes => CheckTriggeredPayers(proposalId, changes, lineId, triggerId, payers, members));

    private Result<ProposalChange, BudgetError> CheckTriggeredPayers(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        TriggerId triggerId,
        IReadOnlyList<Payer> payers,
        IReadOnlySet<UserId> members)
    {
        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (!HasTrigger(changes, triggerId))
        {
            return new TriggerNotFoundError(triggerId);
        }

        if (PayersProblem(payers) is { } problem)
        {
            return new InvalidPayersError(problem);
        }

        return payers.FirstOrDefault(payer => !members.Contains(payer.UserId)) is { } stranger
            ? new PayerNotAMemberError(stranger.UserId)
            : ProposalChange.TriggeredPayers(proposalId, lineId, triggerId, payers);
    }

    /// <summary>
    /// Stages a rental unit's share of an expense line from a trigger's month onwards, as
    /// <see cref="AddTriggeredRentalShare"/> would add it at commit. A line can have several, and of two for a unit that
    /// start in the same month the later staged wins. A share of 0 ends the unit's share.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, of the budget or new in the proposal.</param>
    /// <param name="triggerId">The trigger, of the budget or new in the proposal.</param>
    /// <param name="rentalUnitId">The rental unit.</param>
    /// <param name="percent">The percentage of the line, from 0 to 100.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="rentalUnits">The rental units, among those the share names, that exist. The budget can't tell, so
    /// the caller says.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, or the reasons
    /// <see cref="AddTriggeredRentalShare"/> gives, with the proposal's other changes counted.</returns>
    public Result<ProposalChange, BudgetError> StageTriggeredRentalShare(
        ProposalId proposalId,
        LineId lineId,
        TriggerId triggerId,
        RentalUnitId rentalUnitId,
        decimal percent,
        DateOnly currentMonth,
        IReadOnlySet<RentalUnitId> rentalUnits) =>
        StageChecked(proposalId, changes => CheckTriggeredRentalShare(proposalId, changes, lineId, triggerId, rentalUnitId, percent, currentMonth, rentalUnits));

    private Result<ProposalChange, BudgetError> CheckTriggeredRentalShare(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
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

        LineDirection? direction = _lines.Find(l => l.Id == lineId)?.Direction
            ?? changes.FirstOrDefault(c => c.NewLineId == lineId)?.Direction;
        if (direction is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (direction != LineDirection.Expense)
        {
            return new RentalShareNotExpenseError(lineId);
        }

        if (!rentalUnits.Contains(rentalUnitId))
        {
            return new RentalUnitNotFoundError(rentalUnitId);
        }

        if (!HasTrigger(changes, triggerId))
        {
            return new TriggerNotFoundError(triggerId);
        }

        ProposalChange change = ProposalChange.TriggeredRentalShare(proposalId, lineId, triggerId, rentalUnitId, percent);
        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);

        return ProposedSharesFit(
            lineId,
            changes.Where(c => c.LineId == lineId).Append(change),
            firstOpenMonth,
            firstOpenMonth,
            TriggerMonthsWith(changes, firstOpenMonth))
            ? change
            : new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
    }

    private bool HasTrigger(IReadOnlyList<ProposalChange> changes, TriggerId triggerId) =>
        _triggers.Exists(t => t.Id == triggerId) || changes.Any(c => c.NewTriggerId == triggerId);

    // The triggered who-pays changes of a line with a proposal's on top, added after them in the order they were staged,
    // and without the ones it removes. A staged one has the staged change's ID
    private static List<TriggeredPayerChange> WithTriggeredPayers(IEnumerable<TriggeredPayerChange> stored, IEnumerable<ProposalChange> changes)
    {
        List<ProposalChange> staged = [.. changes];
        List<TriggeredPayerChange> triggered = [.. stored];
        int sequence = triggered.Select(change => change.Sequence).DefaultIfEmpty().Max();
        triggered.RemoveAll(change => staged.Exists(c => c.Removes == RemovedChange.WithId(ProposalChangeKind.TriggeredPayers, change.Id.Value)));
        foreach (ProposalChange change in staged.Where(c => c.Kind == ProposalChangeKind.TriggeredPayers))
        {
            triggered.Add(new TriggeredPayerChange(
                new TriggeredPayerChangeId(change.Id.Value),
                change.TriggerId!.Value,
                [.. change.Payers.Select(payer => payer with { })],
                ++sequence));
        }

        return triggered;
    }

    // The triggered rental shares of a line, the same way
    private static List<TriggeredRentalShare> WithTriggeredShares(IEnumerable<TriggeredRentalShare> stored, IEnumerable<ProposalChange> changes)
    {
        List<ProposalChange> staged = [.. changes];
        List<TriggeredRentalShare> triggered = [.. stored];
        int sequence = triggered.Select(share => share.Sequence).DefaultIfEmpty().Max();
        triggered.RemoveAll(share => staged.Exists(c => c.Removes == RemovedChange.WithId(ProposalChangeKind.TriggeredRentalShare, share.Id.Value)));
        foreach (ProposalChange change in staged.Where(c => c.Kind == ProposalChangeKind.TriggeredRentalShare))
        {
            triggered.Add(new TriggeredRentalShare(
                new TriggeredRentalShareId(change.Id.Value),
                change.TriggerId!.Value,
                change.RentalUnitId!.Value,
                change.Percent!.Value,
                ++sequence));
        }

        return triggered;
    }
}
