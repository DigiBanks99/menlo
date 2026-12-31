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
    /// proposal is deleted with its changes. New triggers are added and triggers moved and renamed first, one whose month
    /// has since frozen in the current month. New lines are added to the plan next, so the changes staged to them land
    /// on them. A dated change staged in an earlier month starts in the current month, and of two that both start there
    /// the later month wins, as the preview shows; an event amount or an override staged in a month that has since been
    /// frozen is left out; a yearly change, a seasonal variation and a conditional change are added beside the line's own,
    /// a yearly change from a month that has since frozen starting in the current month, and a seasonal variation whose
    /// months have all frozen left out; a who-pays change and a rental share start in the current month when they were
    /// staged earlier; a triggered who-pays change and a triggered rental share are added after the line's own, and who paid and a unit's share in months that are over stay. What the proposal removes goes first, except an amount of a month that has since frozen, then percentages are set and cleared, then come the other changes. Every line committed is recalculated from the current month to December and its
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

        // Triggers first, so the changes that follow them have their month. The lines that follow a moved one are
        // recalculated with the rest
        Dictionary<TriggerId, TriggerId> newTriggers = [];
        HashSet<TriggerId> movedTriggers = [];
        foreach (ProposalChange change in changes)
        {
            if (change.Kind == ProposalChangeKind.NewTrigger)
            {
                Trigger added = Trigger.Create(Id, change.TriggerName!, Math.Max(change.Month!.Value, firstOpenMonth));
                _triggers.Add(added);
                newTriggers[change.NewTriggerId!.Value] = added.Id;
                AddDomainEvent(new TriggerAddedEvent(Id, added.Id, added.ExpectedMonth));
            }
            else if (change.Kind == ProposalChangeKind.TriggerChange)
            {
                Trigger trigger = _triggers.Single(t => t.Id == change.TriggerId);
                int? month = change.Month is { } staged && Math.Max(staged, firstOpenMonth) != trigger.ExpectedMonth
                    ? Math.Max(staged, firstOpenMonth)
                    : null;
                ChangeTrigger(trigger, change.TriggerName == trigger.Name ? null : change.TriggerName, month, currentMonth);
                if (month is not null)
                {
                    movedTriggers.Add(trigger.Id);
                }
            }
        }

        // New lines next, so the changes that name them have a line to land on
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

        // What follows a trigger never changes who paid, or a unit's share, in a month that is over
        IReadOnlyDictionary<TriggerId, int> months = TriggerMonths;
        void KeepingFrozen(Line line, Action change)
        {
            Line.FrozenMonths frozen = line.Freeze(Year, currentMonth, months);
            change();
            line.KeepFrozen(frozen, months);
        }

        Line LineFor(LineId lineId) => newLines.GetValueOrDefault(lineId) ?? _lines.Find(l => l.Id == lineId)!;

        // Removals next, so the other changes go on top of what is left. A month that has since frozen keeps its amount
        foreach (ProposalChange change in changes.Where(c => c.Removes is { Month: null } || c.Removes?.Month >= firstOpenMonth))
        {
            Line line = LineFor(change.LineId!.Value);
            KeepingFrozen(line, () => line.Remove(change.Removes!));
        }

        // Percentages then, all of them before anything is replanned: a cleared line keeps what it plans now, and the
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
                case ProposalChangeKind.TriggeredPayers:
                    Line paidFor = LineFor(change.LineId!.Value);
                    TriggerId startsPayers = newTriggers.GetValueOrDefault(change.TriggerId!.Value, change.TriggerId.Value);
                    KeepingFrozen(paidFor, () =>
                    {
                        TriggeredPayerChange added = paidFor.AddTriggeredPayers(startsPayers, change.Payers.Select(payer => payer with { }));
                        AddDomainEvent(new LineTriggeredPayersAddedEvent(Id, paidFor.Id, added.Id, startsPayers));
                    });
                    break;
                case ProposalChangeKind.TriggeredRentalShare:
                    Line shared = LineFor(change.LineId!.Value);
                    TriggerId startsShare = newTriggers.GetValueOrDefault(change.TriggerId!.Value, change.TriggerId.Value);
                    KeepingFrozen(shared, () =>
                    {
                        TriggeredRentalShare added = shared.AddTriggeredRentalShare(startsShare, change.RentalUnitId!.Value, change.Percent!.Value);
                        AddDomainEvent(new LineTriggeredRentalShareAddedEvent(Id, shared.Id, added.Id, startsShare));
                    });
                    break;
                case ProposalChangeKind.ConditionalChange:
                    TriggerId follows = change.TriggerId!.Value;
                    LineFor(change.LineId!.Value).AddConditionalChange(newTriggers.GetValueOrDefault(follows, follows), change.Percent, change.Amount);
                    break;
            }
        }

        // Each line is replanned after the lines it follows, and the lines that follow a changed line or a moved trigger
        // with it
        List<Line> changed = [.. changes.Where(c => c.Target is not null).Select(c => c.Target!.Value).Distinct().Select(LineFor)];
        IEnumerable<Line> moved = _lines.Where(l => l.ConditionalChanges.Any(c => movedTriggers.Contains(c.TriggerId)));
        Dictionary<LineId, IReadOnlyList<PlannedAmount>> written = [];
        foreach (LineId lineId in Graph().FollowersInOrder(WithHomeLoanLines([.. changed.Concat(moved).Select(l => l.Id).Distinct()]), includeRoots: true))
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
        TakeOutSpentRemovals();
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

        HashSet<TriggerId> triggers = [.. _triggers.Select(t => t.Id), .. changes.Where(c => c.NewTriggerId is not null).Select(c => c.NewTriggerId!.Value)];

        foreach (ProposalChange change in changes)
        {
            if (change.TriggerId is { } triggerId && !triggers.Contains(triggerId))
            {
                return new TriggerNotFoundError(triggerId);
            }

            if (change.Kind is ProposalChangeKind.NewTrigger or ProposalChangeKind.TriggerChange)
            {
                continue;
            }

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
                    when IsWorkedOutByHomeLoan(lineId):
                    return new LineIsWorkedOutByHomeLoanError(lineId);
                case ProposalChangeKind.DatedChange or ProposalChangeKind.YearlyChange or ProposalChangeKind.SeasonalVariation or ProposalChangeKind.ConditionalChange
                    when FollowsKnownTax(lineId):
                    return new LineFollowsKnownTaxError(lineId);
                case ProposalChangeKind.DatedChange or ProposalChangeKind.YearlyChange or ProposalChangeKind.SeasonalVariation or ProposalChangeKind.ConditionalChange
                    when PayUsing(lineId) is { } pay:
                    return pay.Refusal(lineId);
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
            }
        }

        foreach (Payslip payslip in _payslips)
        {
            if (payslip.Package is { } package
                && FundsProblem(
                    package,
                    id => WithChanges(LayersOf(_lines.Single(l => l.Id == id)), [.. changes.Where(c => c.LineId == id)], firstOpenMonth).Overrides,
                    firstOpenMonth) is { } funds
                && changes.Any(c => c.LineId is { } touched && package.LineIds.Contains(touched)))
            {
                return funds;
            }
        }

        // The plan's own shares may have changed since these were staged, or one that made room taken out
        Dictionary<TriggerId, int> triggerMonths = TriggerMonthsWith(changes, firstOpenMonth);
        bool fits = changes
            .Where(c => c.Kind is ProposalChangeKind.RentalShareChange or ProposalChangeKind.TriggeredRentalShare)
            .Select(c => c.LineId!.Value)
            .Distinct()
            .All(id => ProposedSharesFit(id, changes.Where(c => c.LineId == id), firstOpenMonth, firstOpenMonth, triggerMonths));

        return fits && MovedSharesFit(changes, firstOpenMonth)
            ? null
            : new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
    }
}
