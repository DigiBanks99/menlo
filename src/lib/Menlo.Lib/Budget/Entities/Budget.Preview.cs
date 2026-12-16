using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Previewing switched-on proposals: the plan calculation over the stored layers with the proposals' changes on top,
/// for open months only, in memory. Nothing in the budget changes.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Previews the plan with proposals switched on, in the order given. Each proposal is applied unless it conflicts
    /// with one applied before it: both change the same line in at least one of the same open months, a conditional
    /// change counting from its trigger's month. A conflicting proposal is blocked, naming the proposal and the line it
    /// clashes with, and its changes are left out. A dated change staged before the first open month starts in it, as
    /// a commit would start it. Frozen months keep what is stored, and so do the lines no applied proposal changes.
    /// </summary>
    /// <param name="proposalIds">The proposals switched on, first switched on first. One given twice counts once.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The preview, or why it can't be made: the budget has no such proposal.</returns>
    public Result<PlanPreview, BudgetError> Preview(IEnumerable<ProposalId> proposalIds, DateOnly currentMonth)
    {
        List<Proposal> switchedOn = [];
        foreach (ProposalId id in proposalIds.Distinct())
        {
            Proposal? proposal = _proposals.Find(p => p.Id == id);
            if (proposal is null)
            {
                return new ProposalNotFoundError(id);
            }

            switchedOn.Add(proposal);
        }

        return Preview(switchedOn, currentMonth);
    }

    /// <summary>
    /// Previews proposals that need not be kept in the budget, such as candidates the agent is checking. Nothing in the
    /// budget changes.
    /// </summary>
    internal Result<PlanPreview, BudgetError> Preview(IReadOnlyList<Proposal> switchedOn, DateOnly currentMonth)
    {
        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        Dictionary<TriggerId, int> triggerMonths = _triggers.ToDictionary(t => t.Id, t => t.ExpectedMonth);

        List<PreviewedProposal> previewed = [];
        List<Proposal> applied = [];
        foreach (Proposal proposal in switchedOn)
        {
            ProposalConflict? conflict = FindConflict(proposal, applied, firstOpenMonth, triggerMonths);
            previewed.Add(new PreviewedProposal(proposal.Id, proposal.Name, conflict));
            if (conflict is null)
            {
                applied.Add(proposal);
            }
        }

        List<ProposalChange> changes = [.. applied.SelectMany(p => p.Changes)];
        List<PreviewedLine> lines = [];
        foreach (Line line in _lines)
        {
            List<ProposalChange> toLine = [.. changes.Where(c => c.LineId == line.Id)];
            if (toLine.Count > 0)
            {
                lines.Add(PreviewLine(line, toLine, currentMonth, firstOpenMonth, triggerMonths));
            }
        }

        lines.AddRange(PreviewFollowers(lines, currentMonth, firstOpenMonth, triggerMonths));

        foreach (Proposal proposal in applied)
        {
            foreach (ProposalChange newLine in proposal.Changes.Where(c => c.Kind == ProposalChangeKind.NewLine))
            {
                lines.Add(PreviewNewLine(proposal, newLine, currentMonth, firstOpenMonth, triggerMonths));
            }
        }

        return new PlanPreview(previewed, lines);
    }

    // The lines that follow a previewed line, directly or through others, worked out from the previewed amounts in the
    // order the plan replans them: a percentage line from its base, net pay from its payslip's lines. An override still
    // wins in its month and a frozen month keeps what is stored, as in a replan. A follower whose plan doesn't change
    // isn't in the answer
    private List<PreviewedLine> PreviewFollowers(
        IReadOnlyList<PreviewedLine> previewed,
        DateOnly currentMonth,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        Dictionary<LineId, PreviewedLine> byLine = previewed.Where(l => !l.IsNew).ToDictionary(l => l.Id);
        List<Line> roots = [.. _lines.Where(l => byLine.ContainsKey(l.Id))];
        List<PreviewedLine> followers = [];
        if (roots.Count == 0)
        {
            return followers;
        }

        Money AmountOf(Line line, int month) =>
            byLine.TryGetValue(line.Id, out PreviewedLine? shown) ? shown.Months[month - 1].Amount : StoredAmount(line, month);

        foreach (Line follower in new PercentageGraph(_lines, _payslips).FollowersInOrder(roots, includeRoots: false))
        {
            Payslip? ownNetPay = _payslips.Find(p => p.NetPayLineId == follower.Id);
            if (ownNetPay is null && follower.Percentage is null)
            {
                continue;
            }

            List<PreviewedMonth> months = [];
            bool changes = false;
            for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
            {
                Money stored = StoredAmount(follower, month);
                Money? overridden = follower.Overrides.FirstOrDefault(o => o.Month == month)?.Amount;
                Money amount = stored;
                Money? calculated = overridden is null ? null : follower.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.CalculatedAmount;
                if (month >= firstOpenMonth)
                {
                    Money worked = ownNetPay is not null
                        ? PayslipCalculator.NetPay(PayslipLinesFor(ownNetPay, month, AmountOf))
                        : PayslipCalculator.PercentOf(follower.Percentage!.Rate, BaseAmountFor(follower.Percentage, month, AmountOf));
                    amount = overridden ?? worked;
                    calculated = overridden is null ? null : worked;
                }

                bool changed = amount != stored;
                changes |= changed;
                months.Add(new PreviewedMonth(
                    month,
                    amount,
                    stored,
                    calculated,
                    PlanCalculator.LayersFor(
                        follower.Changes,
                        follower.YearlyChanges,
                        follower.ConditionalChanges,
                        triggerMonths,
                        follower.Overrides,
                        follower.LineType == LineType.Event ? follower.EventAmounts : null,
                        month,
                        follower.SeasonalVariations),
                    changed));
            }

            if (changes)
            {
                PreviewedLine shown = new(follower.Id, null, follower.CategoryId, follower.Name, follower.Direction, follower.LineType, months);
                byLine[follower.Id] = shown;
                followers.Add(shown);
            }
        }

        return followers;
    }

    // The first clash, in the order the proposal's changes were staged, with a proposal applied before it
    private ProposalConflict? FindConflict(
        Proposal proposal,
        IReadOnlyList<Proposal> applied,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        foreach (ProposalChange change in proposal.Changes.Where(c => c.Kind != ProposalChangeKind.NewLine))
        {
            IReadOnlyList<int> months = change.MonthsChanged(firstOpenMonth, triggerMonths);
            if (months.Count == 0)
            {
                continue;
            }

            foreach (Proposal other in applied)
            {
                List<int> shared =
                [
                    .. other.Changes
                        .Where(c => c.LineId == change.LineId && c.Kind != ProposalChangeKind.NewLine && c.ChangesPayers == change.ChangesPayers)
                        .SelectMany(c => c.MonthsChanged(firstOpenMonth, triggerMonths))
                        .Intersect(months)
                        .Order()
                ];
                if (shared.Count > 0 && _lines.Find(l => l.Id == change.LineId) is { } line)
                {
                    return new ProposalConflict(other.Id, other.Name, line.Id, line.Name, shared);
                }
            }
        }

        return null;
    }

    private PreviewedLine PreviewLine(
        Line line,
        IReadOnlyList<ProposalChange> changes,
        DateOnly currentMonth,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        Money zero = Money.Zero(PlanCalculator.Currency);
        IReadOnlyCollection<EventAmount>? storedEvents = line.LineType == LineType.Event ? line.EventAmounts : null;
        LineLayers proposed = WithChanges(
            line.Changes,
            line.ConditionalChanges,
            storedEvents,
            changes,
            firstOpenMonth);
        IReadOnlyList<PlannedMonth> open = PlanCalculator.Calculate(
            proposed.Changes,
            line.YearlyChanges,
            proposed.ConditionalChanges,
            triggerMonths,
            line.Overrides,
            proposed.EventAmounts,
            Year,
            currentMonth,
            line.SeasonalVariations);
        HashSet<int> changed = [.. changes.Where(c => !c.ChangesPayers).SelectMany(c => c.MonthsChanged(firstOpenMonth, triggerMonths))];
        IReadOnlyList<ProposedPayers> payers = PreviewPayers(line, changes, firstOpenMonth, triggerMonths);

        List<PreviewedMonth> months = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            PlannedAmount? stored = line.PlannedAmounts.FirstOrDefault(p => p.Month == month);
            Money storedAmount = stored?.Amount ?? zero;
            bool overridden = line.Overrides.Any(o => o.Month == month);
            if (open.FirstOrDefault(p => p.Month == month) is { } planned)
            {
                months.Add(new PreviewedMonth(
                    month,
                    planned.Amount,
                    storedAmount,
                    overridden ? planned.CalculatedAmount : null,
                    PlanCalculator.LayersFor(
                        proposed.Changes,
                        line.YearlyChanges,
                        proposed.ConditionalChanges,
                        triggerMonths,
                        line.Overrides,
                        proposed.EventAmounts,
                        month,
                        line.SeasonalVariations),
                    changed.Contains(month)));
            }
            else
            {
                months.Add(new PreviewedMonth(
                    month,
                    storedAmount,
                    storedAmount,
                    overridden ? stored?.CalculatedAmount : null,
                    PlanCalculator.LayersFor(
                        line.Changes,
                        line.YearlyChanges,
                        line.ConditionalChanges,
                        triggerMonths,
                        line.Overrides,
                        storedEvents,
                        month,
                        line.SeasonalVariations),
                    IsProposed: false));
            }
        }

        return new PreviewedLine(line.Id, null, line.CategoryId, line.Name, line.Direction, line.LineType, months)
        {
            Payers = payers
        };
    }

    // Who pays in each month with the who-pays changes on top of the stored splits: a change replaces the dated split
    // starting in its month, a commit starts one staged earlier in the first open month, and a split stands until a
    // later one. Triggered splits start in their trigger's month and beat a dated one of the same month, as stored
    private static List<ProposedPayers> PreviewPayers(
        Line line,
        IReadOnlyList<ProposalChange> changes,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        List<(Line.PayerStart Start, bool Proposed)> starts = [.. line.PayerStarts(triggerMonths).Select(start => (start, false))];
        foreach (ProposalChange change in changes.Where(c => c.ChangesPayers).OrderBy(c => c.Month).ThenBy(c => c.Position))
        {
            int from = Math.Max(change.Month!.Value, firstOpenMonth);
            if (from <= PlanCalculator.MonthsInYear)
            {
                starts.RemoveAll(s => s.Start.Month == from && s.Start.Tier == Line.DatedTier);
                starts.Add((new Line.PayerStart(from, Line.DatedTier, 0, [.. change.Payers.Select(payer => payer with { })]), true));
            }
        }

        List<ProposedPayers> months = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            if (line.KeptPayers.Any(k => k.Month == month))
            {
                months.Add(new ProposedPayers(month, line.PayersFor(month, triggerMonths), false));
                continue;
            }

            (Line.PayerStart Start, bool Proposed)? latest = starts
                .Where(s => s.Start.Month <= month)
                .OrderByDescending(s => s.Start.Month)
                .ThenByDescending(s => s.Start.Tier)
                .ThenByDescending(s => s.Start.Sequence)
                .Select(s => ((Line.PayerStart, bool)?)s)
                .FirstOrDefault();
            months.Add(new ProposedPayers(month, latest?.Start.Payers ?? line.Payers, latest?.Proposed ?? false));
        }

        return months;
    }

    private PreviewedLine PreviewNewLine(
        Proposal proposal,
        ProposalChange newLine,
        DateOnly currentMonth,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        Money zero = Money.Zero(PlanCalculator.Currency);
        LineId id = newLine.NewLineId!.Value;
        LineType lineType = newLine.LineType!.Value;
        List<ProposalChange> changes = [.. proposal.Changes.Where(c => c.LineId == id)];
        LineLayers proposed = WithChanges([], [], lineType == LineType.Event ? [] : null, changes, firstOpenMonth);
        IReadOnlyList<PlannedMonth> open = PlanCalculator.Calculate(
            proposed.Changes,
            [],
            proposed.ConditionalChanges,
            triggerMonths,
            [],
            proposed.EventAmounts,
            Year,
            currentMonth);

        // A new line is all proposal: every open month is new, and a frozen month plans nothing
        List<PreviewedMonth> months = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            PlannedMonth? planned = open.FirstOrDefault(p => p.Month == month);
            months.Add(new PreviewedMonth(
                month,
                planned?.Amount ?? zero,
                zero,
                null,
                planned is null
                    ? []
                    : PlanCalculator.LayersFor(proposed.Changes, [], proposed.ConditionalChanges, triggerMonths, [], proposed.EventAmounts, month),
                planned is not null));
        }

        // The payers it was staged with pay from January; a who-pays change staged for it replaces them from its month
        List<ProposedPayers> payers = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            ProposalChange? change = changes
                .Where(c => c.ChangesPayers && Math.Max(c.Month!.Value, firstOpenMonth) <= month)
                .OrderByDescending(c => Math.Max(c.Month!.Value, firstOpenMonth))
                .ThenByDescending(c => c.Position)
                .FirstOrDefault();
            payers.Add(new ProposedPayers(month, [.. (change ?? newLine).Payers.Select(payer => payer with { })], change is not null));
        }

        return new PreviewedLine(
            id,
            proposal.Id,
            newLine.CategoryId!.Value,
            newLine.LineName!,
            newLine.Direction!.Value,
            lineType,
            months)
        {
            Payers = payers
        };
    }

    // The stored layers a proposal changes, with its changes on top and nothing stored touched: a dated change at the
    // month a commit would start it in, replacing one stored there, an event amount replacing the month's, and a
    // conditional change beside the stored ones
    private static LineLayers WithChanges(
        IEnumerable<DatedChange> storedChanges,
        IEnumerable<ConditionalChange> storedConditional,
        IEnumerable<EventAmount>? storedEvents,
        IEnumerable<ProposalChange> changes,
        int firstOpenMonth)
    {
        Dictionary<int, DatedChange> dated = storedChanges.ToDictionary(c => c.Month, c => new DatedChange(c.Month, c.Amount));
        List<ConditionalChange> conditional = [.. storedConditional];
        Dictionary<int, EventAmount>? events = storedEvents?.ToDictionary(e => e.Month, e => new EventAmount(e.Month, e.Amount));

        // Two staged before the first open month both start in it, so the later month wins, as it would at commit
        foreach (ProposalChange change in changes.OrderBy(c => c.Month).ThenBy(c => c.Position))
        {
            switch (change.Kind)
            {
                case ProposalChangeKind.DatedChange:
                    int from = Math.Max(change.Month!.Value, firstOpenMonth);
                    if (from <= PlanCalculator.MonthsInYear)
                    {
                        dated[from] = new DatedChange(from, change.Amount!.Value);
                    }

                    break;
                case ProposalChangeKind.EventAmount when events is not null && change.Month >= firstOpenMonth:
                    events[change.Month!.Value] = new EventAmount(change.Month.Value, change.Amount!.Value);
                    break;
                case ProposalChangeKind.ConditionalChange:
                    conditional.Add(new ConditionalChange(
                        ConditionalChangeId.NewId(),
                        change.TriggerId!.Value,
                        change.Percent,
                        change.Amount));
                    break;
            }
        }

        return new LineLayers([.. dated.Values], conditional, events?.Values.ToList());
    }

    private sealed record LineLayers(
        IReadOnlyCollection<DatedChange> Changes,
        IReadOnlyCollection<ConditionalChange> ConditionalChanges,
        IReadOnlyCollection<EventAmount>? EventAmounts);
}
