using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The removals staged into a budget's proposals: changes a line of the plan has, which it no longer has once the
/// proposal is committed.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Stages that a line no longer has a change the plan holds: an override or an event amount by its month, or a yearly
    /// change, a seasonal variation, a conditional change, a triggered who-pays change or a triggered rental share by its
    /// ID. The plan keeps it until the proposal is committed.
    /// Staging the same removal again keeps the one there, and removing an override or an event amount takes out the one
    /// staged for that month.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line of the plan. A new line of the proposal has none of the plan's changes.</param>
    /// <param name="removes">The change to remove.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The staged removal, or why it was refused: the budget has no such proposal, the change is of a kind that
    /// can't be removed or doesn't say which one it is, or the reasons removing it from the plan gives.</returns>
    public Result<ProposalChange, BudgetError> StageRemoval(
        ProposalId proposalId,
        LineId lineId,
        RemovedChange removes,
        DateOnly currentMonth)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        if (RemovalProblem(lineId, removes, currentMonth) is { } problem)
        {
            return problem;
        }

        if (proposal.Changes.FirstOrDefault(c => c.LineId == lineId && c.Removes == removes) is { } existing)
        {
            return existing;
        }

        if (proposal.Changes.FirstOrDefault(c => c.Kind == removes.Kind && c.LineId == lineId && c.Month == removes.Month) is { } staged
            && removes.Month is not null)
        {
            proposal.TakeOut(staged.Id);
        }

        return Stage(proposal, ProposalChange.Removal(proposalId, lineId, removes));
    }

    // Why the plan's change can't be removed, with the errors its own removal gives; nothing when it can
    private BudgetError? RemovalProblem(LineId lineId, RemovedChange removes, DateOnly currentMonth)
    {
        switch (removes)
        {
            case { Kind: ProposalChangeKind.Override or ProposalChangeKind.EventAmount, Month: { } month, Id: null }:
                if (month is < 1 or > PlanCalculator.MonthsInYear)
                {
                    return new InvalidMonthError(month);
                }

                if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
                {
                    return removes.Kind == ProposalChangeKind.Override
                        ? new OverrideMonthFrozenError(month)
                        : new EventAmountMonthFrozenError(month);
                }

                break;
            case
            {
                Kind: ProposalChangeKind.YearlyChange or ProposalChangeKind.SeasonalVariation or ProposalChangeKind.ConditionalChange
                or ProposalChangeKind.TriggeredPayers or ProposalChangeKind.TriggeredRentalShare, Month: null, Id: not null
            }:
                break;
            default:
                return new InvalidProposalChangeError(
                    "A removal names an override or an event amount by its month, or a yearly change, a seasonal variation, a conditional change, a triggered who-pays change or a triggered rental share by its ID.");
        }

        if (_lines.Find(l => l.Id == lineId) is not { } line)
        {
            return new LineNotFoundError(lineId);
        }

        if (removes.Kind == ProposalChangeKind.EventAmount && line.LineType != LineType.Event)
        {
            return new NotAnEventLineError(lineId);
        }

        return line.Has(removes)
            ? null
            : removes.Kind switch
            {
                ProposalChangeKind.Override => new OverrideNotFoundError(lineId, removes.Month!.Value),
                ProposalChangeKind.EventAmount => new EventAmountNotFoundError(lineId, removes.Month!.Value),
                ProposalChangeKind.YearlyChange => new YearlyChangeNotFoundError(new YearlyChangeId(removes.Id!.Value)),
                ProposalChangeKind.SeasonalVariation => new SeasonalVariationNotFoundError(new SeasonalVariationId(removes.Id!.Value)),
                ProposalChangeKind.TriggeredPayers or ProposalChangeKind.TriggeredRentalShare => new TriggerEffectNotFoundError(removes.Id!.Value),
                _ => new ConditionalChangeNotFoundError(new ConditionalChangeId(removes.Id!.Value))
            };
    }

    // Takes out the staged removal of an override or an event amount, because an amount is staged for the month instead
    private static void ReplaceRemoval(Proposal proposal, ProposalChange change)
    {
        if (change is { Kind: ProposalChangeKind.Override or ProposalChangeKind.EventAmount, Month: { } month }
            && proposal.Changes.FirstOrDefault(c => c.LineId == change.LineId && c.Removes == RemovedChange.InMonth(change.Kind, month)) is { } removal)
        {
            proposal.TakeOut(removal.Id);
        }
    }

    // A removal of a change the plan no longer has has nothing left to remove, whichever way the change went
    private void TakeOutSpentRemovals()
    {
        foreach (Proposal proposal in _proposals)
        {
            proposal.TakeOutRemovals(removal => _lines.Find(l => l.Id == removal.LineId)?.Has(removal.Removes!) != true);
        }
    }

    // The open months a change changes its line in. A removal changes those the change it removes shapes in the plan, one
    // that follows a trigger from the month the plan expects its trigger in
    private IReadOnlyList<int> MonthsChangedBy(
        ProposalChange change,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        if (change.Removes is not { } removes)
        {
            return change.MonthsChanged(firstOpenMonth, triggerMonths);
        }

        Line? line = _lines.Find(l => l.Id == change.LineId);
        static IEnumerable<int> From(int? month) => month is { } from ? Enumerable.Range(from, PlanCalculator.MonthsInYear - from + 1) : [];
        IEnumerable<int> FromTrigger(TriggerId? followed) => From(_triggers.Find(t => t.Id == followed)?.ExpectedMonth);
        IEnumerable<int> months = removes.Kind switch
        {
            ProposalChangeKind.YearlyChange => From(line?.YearlyChanges.FirstOrDefault(y => y.Id.Value == removes.Id)?.FromMonth),
            ProposalChangeKind.SeasonalVariation => line?.SeasonalVariations.FirstOrDefault(v => v.Id.Value == removes.Id)?.Months ?? [],
            ProposalChangeKind.ConditionalChange => FromTrigger(line?.ConditionalChanges.FirstOrDefault(c => c.Id.Value == removes.Id)?.TriggerId),
            ProposalChangeKind.TriggeredPayers => FromTrigger(line?.TriggeredPayerChanges.FirstOrDefault(c => c.Id.Value == removes.Id)?.TriggerId),
            ProposalChangeKind.TriggeredRentalShare => FromTrigger(line?.TriggeredRentalShares.FirstOrDefault(s => s.Id.Value == removes.Id)?.TriggerId),
            _ => [removes.Month!.Value]
        };

        return [.. months.Where(month => month >= firstOpenMonth)];
    }
}
