using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The triggers staged into a budget's proposals: new ones, and other months or names for the budget's own. The
/// budget's triggers stay as they are until the proposal is committed.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Stages a trigger that is still expected: it exists only inside the proposal until the proposal is committed.
    /// Changes staged afterwards name it by <see cref="ProposalChange.NewTriggerId"/>, and
    /// <see cref="StageTriggerChange"/> given that ID replaces its name or month.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="name">The trigger's name. Spaces around it are trimmed.</param>
    /// <param name="expectedMonth">The month, from 1 to 12, it is expected in. It can't be before the current month. One
    /// whose month has frozen by commit is expected in the first open month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, or the reasons
    /// <see cref="AddTrigger"/> gives.</returns>
    public Result<ProposalChange, BudgetError> StageNewTrigger(
        ProposalId proposalId,
        string? name,
        int expectedMonth,
        DateOnly currentMonth)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        if (!TextRule.TryTrim(name, Trigger.MaxNameLength, out string? trimmed))
        {
            return new InvalidTriggerNameError(name);
        }

        UnitResult<BudgetError> month = CheckTriggerMonth(expectedMonth, currentMonth);

        return month.IsFailure
            ? month.Error
            : Stage(proposal, ProposalChange.NewTrigger(proposalId, trimmed, expectedMonth));
    }

    /// <summary>
    /// Stages another month for a trigger of the budget, another name, or both, as <see cref="UpdateTrigger"/> would
    /// change it at commit. There is one for each trigger in a proposal: staging another replaces it, with what it leaves
    /// out as the budget has it. For a new trigger of the proposal it changes the new trigger itself, which keeps what is
    /// left out.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="triggerId">The trigger, of the budget or new in the proposal.</param>
    /// <param name="name">The new name, or <see langword="null"/> to leave the name.</param>
    /// <param name="expectedMonth">The new month, from 1 to 12, or <see langword="null"/> to leave the month. It can't be
    /// before the current month. One that has frozen by commit becomes the first open month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, neither a name nor a month was
    /// given, or the reasons <see cref="UpdateTrigger"/> gives, with the proposal's other changes counted.</returns>
    public Result<ProposalChange, BudgetError> StageTriggerChange(
        ProposalId proposalId,
        TriggerId triggerId,
        string? name,
        int? expectedMonth,
        DateOnly currentMonth)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        ProposalChange? newTrigger = proposal.Changes.FirstOrDefault(c => c.NewTriggerId == triggerId);
        if (newTrigger is null && !_triggers.Exists(t => t.Id == triggerId))
        {
            return new TriggerNotFoundError(triggerId);
        }

        if (name is null && expectedMonth is null)
        {
            return new InvalidProposalChangeError("A trigger change needs a new month or a new name.");
        }

        string? trimmed = null;
        if (name is not null && !TextRule.TryTrim(name, Trigger.MaxNameLength, out trimmed))
        {
            return new InvalidTriggerNameError(name);
        }

        if (expectedMonth is { } month)
        {
            UnitResult<BudgetError> checkedMonth = CheckTriggerMonth(month, currentMonth);
            if (checkedMonth.IsFailure)
            {
                return checkedMonth.Error;
            }
        }

        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        if (newTrigger is not null)
        {
            (string? oldName, int? oldMonth) = (newTrigger.TriggerName, newTrigger.Month);
            newTrigger.ReplaceTrigger(trimmed ?? oldName, expectedMonth ?? oldMonth);
            if (!MovedSharesFit(proposal.Changes, firstOpenMonth))
            {
                newTrigger.ReplaceTrigger(oldName, oldMonth);
                return new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
            }

            AddDomainEvent(new ProposalChangeStagedEvent(Id, proposalId, newTrigger.Id));
            return newTrigger;
        }

        ProposalChange change = ProposalChange.TriggerChange(proposalId, triggerId, trimmed, expectedMonth);
        ProposalChange? existing = proposal.Changes.FirstOrDefault(c =>
            c.Kind == ProposalChangeKind.TriggerChange && c.TriggerId == triggerId);
        if (!MovedSharesFit([.. proposal.Changes.Where(c => c != existing), change], firstOpenMonth))
        {
            return new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
        }

        if (existing is not null)
        {
            existing.ReplaceTrigger(trimmed, expectedMonth);
            AddDomainEvent(new ProposalChangeStagedEvent(Id, proposalId, existing.Id));
            return existing;
        }

        return Stage(proposal, change);
    }

    // The month each trigger is expected in with the new and moved triggers of some changes on top of the budget's. One
    // staged for a month that has since frozen is expected in the first open month, as a commit would put it
    private Dictionary<TriggerId, int> TriggerMonthsWith(IEnumerable<ProposalChange> changes, int firstOpenMonth)
    {
        Dictionary<TriggerId, int> months = _triggers.ToDictionary(t => t.Id, t => t.ExpectedMonth);
        if (firstOpenMonth > PlanCalculator.MonthsInYear)
        {
            return months;
        }

        foreach (ProposalChange change in changes)
        {
            switch (change.Kind)
            {
                case ProposalChangeKind.NewTrigger:
                    months[change.NewTriggerId!.Value] = Math.Max(change.Month!.Value, firstOpenMonth);
                    break;
                case ProposalChangeKind.TriggerChange when change.Month is { } month && months.ContainsKey(change.TriggerId!.Value):
                    months[change.TriggerId.Value] = Math.Max(month, firstOpenMonth);
                    break;
            }
        }

        return months;
    }

    // Whether every line whose triggered rental shares move with a proposal's triggers, its own or staged, would still have rental units
    // carrying 100 percent or less of it, with the proposal's own shares counted
    private bool MovedSharesFit(IReadOnlyList<ProposalChange> changes, int firstOpenMonth)
    {
        Dictionary<TriggerId, int> months = TriggerMonthsWith(changes, firstOpenMonth);
        HashSet<TriggerId> moved =
        [
            .. changes
                .Where(c => c.Kind is ProposalChangeKind.TriggerChange or ProposalChangeKind.NewTrigger)
                .Select(c => c.NewTriggerId ?? c.TriggerId!.Value)
        ];

        return _lines
            .Where(l => l.TriggeredRentalShares.Any(s => moved.Contains(s.TriggerId)))
            .Select(l => l.Id)
            .Concat(changes
                .Where(c => c.Kind == ProposalChangeKind.TriggeredRentalShare && moved.Contains(c.TriggerId!.Value))
                .Select(c => c.LineId!.Value))
            .Distinct()
            .All(id => ProposedSharesFit(id, changes.Where(c => c.LineId == id), firstOpenMonth, firstOpenMonth, months));
    }
}
