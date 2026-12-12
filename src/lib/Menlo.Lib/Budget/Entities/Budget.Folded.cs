using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What next year's budget remembers of the triggers folded into it at year copy.
/// </summary>
public sealed partial class Budget
{
    private readonly List<FoldedTrigger> _foldedTriggers = [];
    private readonly List<FoldedProposalChange> _foldedProposalChanges = [];

    /// <summary>
    /// Gets the triggers that had happened when this budget was copied from the year before and were folded into it:
    /// each with its name and month. A budget made any other way has none.
    /// </summary>
    public IReadOnlyCollection<FoldedTrigger> FoldedTriggers => _foldedTriggers.AsReadOnly();

    /// <summary>
    /// Gets the conditional changes year copy dismissed from proposals because their trigger had happened and was folded
    /// in. A budget made any other way has none.
    /// </summary>
    public IReadOnlyCollection<FoldedProposalChange> FoldedProposalChanges => _foldedProposalChanges.AsReadOnly();

    /// <summary>
    /// Puts back a trigger year copy folded into this budget, so it is expected again as it was in the year before. The
    /// trigger comes back with the name and month it had, and its effects follow it again: its conditional changes, who
    /// pays and rental shares. What it did to each line's January baseline, who pays and rental shares is taken out of
    /// what year copy wrote, from what the budget remembers of the lines: the baseline is the unfolded one with the
    /// triggers still folded applied, as copying with only those as happened would give. What the household has
    /// changed since is kept: a January baseline, split or rental share that is no longer what year copy wrote stays as
    /// it is, and so do dated changes, overrides, event amounts, yearly changes and seasonal variations, which sit on
    /// top. Each change dismissed from a proposal because of the trigger goes back into it, pointing at the new
    /// trigger, unless its proposal or its line has gone. Nothing changes unless the trigger can be put back.
    /// </summary>
    /// <param name="foldedTriggerId">The folded trigger.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>. A month the trigger
    /// had that has passed lands in January, as in year copy.</param>
    /// <returns>The expected trigger, or why it can't be put back: the budget has no such folded trigger, or its year is
    /// closed.</returns>
    public Result<Trigger, BudgetError> UnfoldTrigger(FoldedTriggerId foldedTriggerId, DateOnly currentMonth)
    {
        FoldedTrigger? folded = _foldedTriggers.Find(f => f.Id == foldedTriggerId);
        if (folded is null)
        {
            return new TriggerNotFoldedError(foldedTriggerId);
        }

        if (BudgetCalendar.FirstOpenMonth(Year, currentMonth) > PlanCalculator.MonthsInYear)
        {
            return new TriggerYearClosedError(Year);
        }

        // The month it had in the year it came from, in January when that month has passed, as year copy does
        bool passed = BudgetCalendar.StateOf(Year - 1, folded.ExpectedMonth, currentMonth) == BudgetMonthState.Frozen;
        IReadOnlyDictionary<TriggerId, int> before = TriggerMonths;
        Trigger trigger = Trigger.Create(Id, folded.Name, passed ? 1 : folded.ExpectedMonth);
        _triggers.Add(trigger);
        IReadOnlyDictionary<TriggerId, int> after = TriggerMonths;

        Dictionary<FoldedTriggerId, int> months = _foldedTriggers.ToDictionary(f => f.Id, f => f.ExpectedMonth);
        foreach (Line line in _lines.Where(l => l.FoldedEffects.Any(e => e.FoldedTriggerId == foldedTriggerId)).ToList())
        {
            if (line.Unfold(foldedTriggerId, trigger.Id, months, Year, currentMonth, before, after))
            {
                Replan(line, currentMonth);
            }
        }

        // Back into the proposals they were dismissed from, as they were; one whose proposal or line has gone is let go
        foreach (FoldedProposalChange dismissed in _foldedProposalChanges
                     .Where(c => c.FoldedTriggerId == foldedTriggerId)
                     .OrderBy(c => c.Position)
                     .ToList())
        {
            Proposal? proposal = _proposals.Find(p => p.Id == dismissed.ProposalId);
            if (proposal is not null
                && (_lines.Exists(l => l.Id == dismissed.LineId) || proposal.Changes.Any(c => c.NewLineId == dismissed.LineId)))
            {
                proposal.Restore(
                    ProposalChange.ConditionalChange(proposal.Id, dismissed.LineId, trigger.Id, dismissed.Percent, dismissed.Amount),
                    dismissed.Position);
            }
        }

        _foldedProposalChanges.RemoveAll(c => c.FoldedTriggerId == foldedTriggerId);
        _foldedTriggers.Remove(folded);
        AddDomainEvent(new TriggerUnfoldedEvent(Id, foldedTriggerId, trigger.Id));

        return trigger;
    }
}
