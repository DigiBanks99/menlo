using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Committing a proposal: its changes become the plan's, from the current month, and the proposal is deleted.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Commits a proposal: every change in it is applied to the plan from the current month, as one commit, and the
    /// proposal is deleted with its changes. New lines are added to the plan first, so the changes staged to them land
    /// on them. A dated change staged in an earlier month starts in the current month, and of two that both start there
    /// the later month wins, as the preview shows; an event amount or an override staged in a month that has since been
    /// frozen is left out; a yearly change, a seasonal variation and a conditional change are added beside the line's own,
    /// a yearly change from a month that has since frozen starting in the current month, and a seasonal variation whose
    /// months have all frozen left out; a who-pays change and a rental share start in the current month when they were
    /// staged earlier. Percentages are set and cleared before the other changes. Every line committed is recalculated from the current month to December and its
    /// category is marked set up. Other proposals stay as they are. It is all or nothing:
    /// nothing changes when it is refused.
    /// </summary>
    /// <param name="proposalId">The proposal to commit.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What was written for each line committed, in the order the proposal first changes it, or why it was
    /// refused: the budget has no such proposal, every month of the year is frozen, or a change no longer fits its
    /// line, because the line, its category or its trigger has gone, the line's type has changed, its rental units would
    /// carry more than all of it or it would follow itself.</returns>
    public Result<IReadOnlyList<CommittedLine>, BudgetError> CommitProposal(ProposalId proposalId, DateOnly currentMonth)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        if (firstOpenMonth > PlanCalculator.MonthsInYear)
        {
            return new ProposalYearFrozenError(Year);
        }

        IReadOnlyList<ProposalChange> changes = proposal.Changes;
        if (CommitProblem(changes, firstOpenMonth) is { } problem)
        {
            return problem;
        }

        // New lines first, so the changes that name them have a line to land on
        Dictionary<LineId, Line> newLines = [];
        foreach (ProposalChange newLine in changes.Where(c => c.Kind == ProposalChangeKind.NewLine))
        {
            Line added = Line.Create(
                Id,
                newLine.CategoryId!.Value,
                newLine.LineName!,
                newLine.Direction!.Value,
                newLine.LineType!.Value,
                newLine.Payers.Select(payer => payer with { }),
                newLine.Beneficiary!,
                newLine.CanBeCut);
            _lines.Add(added);
            newLines[newLine.NewLineId!.Value] = added;
            AddDomainEvent(new LineAddedEvent(Id, added.Id, added.CategoryId, added.Name));
        }

        Line LineFor(LineId lineId) => newLines.GetValueOrDefault(lineId) ?? _lines.Find(l => l.Id == lineId)!;

        // Percentages first, all of them before anything is replanned: a cleared line keeps what it plans now, and the
        // other changes go on top
        foreach (ProposalChange change in changes.Where(c => c.Kind == ProposalChangeKind.PercentageChange))
        {
            Line line = LineFor(change.LineId!.Value);
            Percentage? percentage = change.Percentage is { Base.LineId: { } baseLineId } followed
                ? Percentage.Restore(followed.Rate, PercentageBase.OfLine(LineFor(baseLineId).Id))
                : change.Percentage;
            if (percentage == line.Percentage)
            {
                continue;
            }

            if (percentage is null)
            {
                line.TypeOpenMonths(firstOpenMonth);
            }

            line.SetPercentage(percentage);
            AddDomainEvent(new LinePercentageChangedEvent(Id, line.Id, percentage));
        }

        // Two staged before the current month both start in it, so the later month wins
        foreach (ProposalChange change in changes.OrderBy(c => c.Month).ThenBy(c => c.Position))
        {
            switch (change.Kind)
            {
                case ProposalChangeKind.DatedChange:
                    LineFor(change.LineId!.Value).SetBaseline(Math.Max(change.Month!.Value, firstOpenMonth), change.Amount!.Value);
                    break;
                case ProposalChangeKind.EventAmount when change.Month >= firstOpenMonth:
                    LineFor(change.LineId!.Value).SetEventAmount(change.Month.Value, change.Amount!.Value);
                    break;
                case ProposalChangeKind.Override when change.Month >= firstOpenMonth:
                    LineFor(change.LineId!.Value).SetOverride(change.Month.Value, change.Amount!.Value);
                    break;
                case ProposalChangeKind.YearlyChange:
                    LineFor(change.LineId!.Value).AddYearlyChange(
                        new YearlyChangeId(change.Id.Value),
                        Math.Max(change.Month!.Value, firstOpenMonth),
                        change.Percent,
                        change.Amount);
                    break;
                case ProposalChangeKind.SeasonalVariation when change.Months!.Any(month => month >= firstOpenMonth):
                    LineFor(change.LineId!.Value).AddSeasonalVariation(
                        new SeasonalVariationId(change.Id.Value),
                        change.Months!,
                        firstOpenMonth,
                        change.Percent,
                        change.Amount);
                    break;
                case ProposalChangeKind.PayersChange:
                    int payersFrom = Math.Max(change.Month!.Value, firstOpenMonth);
                    LineFor(change.LineId!.Value).SetPayersFrom(payersFrom, change.Payers);
                    AddDomainEvent(new LinePayersChangedEvent(Id, change.LineId!.Value, payersFrom));
                    break;
                case ProposalChangeKind.RentalShareChange:
                    int shareFrom = Math.Max(change.Month!.Value, firstOpenMonth);
                    LineFor(change.LineId!.Value).SetRentalShare(change.RentalUnitId!.Value, shareFrom, change.Percent!.Value);
                    AddDomainEvent(new LineRentalShareSetEvent(Id, change.LineId!.Value, change.RentalUnitId.Value, shareFrom, change.Percent.Value));
                    break;
                case ProposalChangeKind.ConditionalChange:
                    LineFor(change.LineId!.Value).AddConditionalChange(change.TriggerId!.Value, change.Percent, change.Amount);
                    break;
            }
        }

        // Each line is replanned after the lines it follows, and the lines that follow a changed one with it
        List<Line> changed = [.. changes.Select(c => c.Target!.Value).Distinct().Select(LineFor)];
        Dictionary<LineId, IReadOnlyList<PlannedAmount>> written = [];
        foreach (LineId lineId in Graph().FollowersInOrder([.. changed.Select(l => l.Id)], includeRoots: true))
        {
            written[lineId] = ReplanOne(LineFor(lineId), currentMonth);
        }

        List<CommittedLine> committed = [];
        foreach (Line line in changed)
        {
            committed.Add(new CommittedLine(line.Id, written[line.Id]));
            _categories.Find(c => c.Id == line.CategoryId)?.MarkSetUp();
        }

        _proposals.Remove(proposal);
        AddDomainEvent(new ProposalCommittedEvent(Id, proposalId, firstOpenMonth, [.. committed.Select(c => c.LineId)]));

        return committed;
    }

    // What stops a proposal's changes being applied to the plan as it is now, checked before anything changes
    private BudgetError? CommitProblem(IReadOnlyList<ProposalChange> changes, int firstOpenMonth)
    {
        Dictionary<LineId, LineType> types = changes
            .Where(c => c.Kind == ProposalChangeKind.NewLine)
            .ToDictionary(c => c.NewLineId!.Value, c => c.LineType!.Value);

        // What a proposal types on a line it gives a percentage to is kept beneath it, as in the plan
        HashSet<LineId> percentages = [.. changes.Where(c => c.Kind == ProposalChangeKind.PercentageChange).Select(c => c.LineId!.Value)];

        foreach (ProposalChange change in changes)
        {
            if (change.Kind == ProposalChangeKind.NewLine)
            {
                if (!_categories.Exists(c => c.Id == change.CategoryId))
                {
                    return new CategoryNotFoundError(change.CategoryId!.Value);
                }

                continue;
            }

            LineId lineId = change.LineId!.Value;
            LineType? lineType = _lines.Find(l => l.Id == lineId)?.LineType
                ?? (types.TryGetValue(lineId, out LineType staged) ? staged : null);
            switch (change.Kind)
            {
                case var _ when lineType is null:
                    return new LineNotFoundError(lineId);
                case ProposalChangeKind.DatedChange or ProposalChangeKind.YearlyChange or ProposalChangeKind.SeasonalVariation or ProposalChangeKind.ConditionalChange
                    when _lines.Find(l => l.Id == lineId)?.Percentage is not null && !percentages.Contains(lineId):
                    return new LineIsCalculatedError(lineId);
                case ProposalChangeKind.PercentageChange
                    when change.Percentage is { } percentage && StagedPercentageProblem(changes, lineId, percentage) is { } refused:
                    return refused;
                case ProposalChangeKind.DatedChange or ProposalChangeKind.SeasonalVariation when lineType == LineType.Event:
                    return new InvalidProposalChangeError(
                        "A line in the proposal is now an event line, so it has no baseline to change. Take the change out first.");
                case ProposalChangeKind.EventAmount when lineType != LineType.Event:
                    return new NotAnEventLineError(lineId);
                case ProposalChangeKind.ConditionalChange when !_triggers.Exists(t => t.Id == change.TriggerId):
                    return new TriggerNotFoundError(change.TriggerId!.Value);
            }
        }

        // The plan's own shares may have changed since these were staged, or one that made room taken out
        foreach (IGrouping<LineId, ProposalChange> shares in changes
            .Where(c => c.Kind == ProposalChangeKind.RentalShareChange)
            .GroupBy(c => c.LineId!.Value))
        {
            if (!ProposedSharesFit(shares.Key, shares, firstOpenMonth, firstOpenMonth))
            {
                return new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
            }
        }

        return null;
    }
}
