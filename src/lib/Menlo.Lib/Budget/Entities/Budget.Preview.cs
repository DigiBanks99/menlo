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
    /// change counting from its trigger's month and moving a trigger changing the lines that follow it between its two
    /// months; both change the same trigger; or their percentages would together make a line follow itself. A conflicting proposal is blocked, naming the proposal and the line it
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
        List<PreviewedProposal> previewed = [];
        List<Proposal> applied = [];
        foreach (Proposal proposal in switchedOn)
        {
            ProposalConflict? conflict = FindConflict(proposal, applied, firstOpenMonth);
            previewed.Add(new PreviewedProposal(proposal.Id, proposal.Name, conflict));
            if (conflict is null)
            {
                applied.Add(proposal);
            }
        }

        ILookup<LineId?, ProposalChange> changes = applied.SelectMany(p => p.Changes).ToLookup(c => c.LineId);
        List<PreviewedLine> lines = PreviewLines(applied, changes, currentMonth, firstOpenMonth);

        return new PlanPreview(previewed, lines) { Triggers = PreviewTriggers(applied, firstOpenMonth) };
    }

    private List<PreviewedTrigger> PreviewTriggers(IReadOnlyList<Proposal> applied, int firstOpenMonth)
    {
        List<ProposalChange> changes = [.. applied.SelectMany(p => p.Changes)];
        Dictionary<TriggerId, int> months = TriggerMonthsWith(changes, firstOpenMonth);

        return
        [
            .. _triggers.Select(trigger => new PreviewedTrigger(
                trigger.Id,
                null,
                changes.Find(c => c.Kind == ProposalChangeKind.TriggerChange && c.TriggerId == trigger.Id)?.TriggerName ?? trigger.Name,
                months[trigger.Id],
                trigger.State,
                trigger.Name,
                trigger.ExpectedMonth)),
            .. changes.Where(c => c.Kind == ProposalChangeKind.NewTrigger).Select(change => new PreviewedTrigger(
                change.NewTriggerId!.Value,
                change.ProposalId,
                change.TriggerName!,
                months.GetValueOrDefault(change.NewTriggerId.Value, change.Month!.Value),
                TriggerState.Expected,
                null,
                null))
        ];
    }

    // The lines the changes name or whose trigger they move, then the lines that follow one, directly or through others, whose plan changes
    // (the home loan's interest and capital move together, so one follows the other, and both follow its extra payments), and
    // then the proposals' new lines. They are worked out in the order the plan replans them, with the proposals'
    // percentages in place of the stored ones, so a line that follows another reads its previewed amounts
    private List<PreviewedLine> PreviewLines(
        IReadOnlyList<Proposal> applied,
        ILookup<LineId?, ProposalChange> changes,
        DateOnly currentMonth,
        int firstOpenMonth)
    {
        TriggerPlan triggers = new(TriggerMonths, TriggerMonthsWith(applied.SelectMany(p => p.Changes), firstOpenMonth));
        List<Line> changed = [.. _lines.Where(l => changes.Contains(l.Id) || triggers.Moved.Any(l.HasEffectsOf))];
        HashSet<LineId> changedIds = [.. changed.Select(l => l.Id)];
        Dictionary<LineId, PreviewedLine> byLine = [];
        List<PreviewedLine> followers = [];
        List<(Proposal Proposal, ProposalChange Change)> newLines =
        [
            .. applied.SelectMany(p => p.Changes.Where(c => c.Kind == ProposalChangeKind.NewLine).Select(c => (p, c)))
        ];
        List<PercentageGraph.Shape> shapes = ShapesWith(applied.SelectMany(p => p.Changes));
        Dictionary<LineId, Percentage?> percentages = shapes.ToDictionary(shape => shape.LineId, shape => shape.Percentage);

        Money AmountOf(LineId lineId, int month) =>
            byLine.TryGetValue(lineId, out PreviewedLine? shown) ? shown.Months[month - 1].Amount : StoredAmount(lineId, month);

        // Worked out when the first line needs them, which is after the extra payments they follow
        Lazy<IReadOnlyList<HomeLoanMonth>> loanMonths = new(() => HomeLoan is { } loan
            ? HomeLoanMonths(loan, currentMonth, id => WithChanges(LayersOf(_lines.Find(l => l.Id == id)!), [.. changes[id]], firstOpenMonth).Overrides, AmountOf)
            : []);
        IReadOnlyCollection<LineId> roots = WithHomeLoanLines(
            [.. changed.Select(line => line.Id), .. newLines.Select(line => line.Change.NewLineId!.Value)]);
        foreach (LineId lineId in new PercentageGraph(shapes, _payslips).FollowersInOrder(roots, includeRoots: true))
        {
            if (_lines.Find(l => l.Id == lineId) is not { } line)
            {
                (Proposal proposal, ProposalChange newLine) = newLines.First(l => l.Change.NewLineId == lineId);
                byLine[lineId] = PreviewNewLine(proposal, newLine, percentages[lineId], AmountOf, currentMonth, firstOpenMonth, triggers.Months);
                continue;
            }

            List<ProposalChange> toLine = [.. changes[line.Id]];
            PreviewedLine shown = PreviewLine(
                line, toLine, percentages[lineId], WorkedOut(line, percentages[lineId], AmountOf, loanMonths), currentMonth, firstOpenMonth, triggers);
            if (changedIds.Contains(line.Id))
            {
                byLine[line.Id] = shown;
            }
            else if (shown.Months.Any(m => m.IsProposed))
            {
                byLine[line.Id] = shown;
                followers.Add(shown);
            }
        }

        return
        [
            .. changed.Select(line => byLine[line.Id]),
            .. followers,
            .. newLines.Select(line => byLine[line.Change.NewLineId!.Value])
        ];
    }

    // The first clash, in the order the proposal's changes were staged, with a proposal applied before it
    private ProposalConflict? FindConflict(
        Proposal proposal,
        IReadOnlyList<Proposal> applied,
        int firstOpenMonth)
    {
        // Every change is read with the triggers where all of the proposals together put them
        Dictionary<TriggerId, int> triggerMonths = TriggerMonthsWith(applied.Append(proposal).SelectMany(p => p.Changes), firstOpenMonth);
        List<Touch> TouchesOf(Proposal one, ProposalChange change, IEnumerable<Proposal> others) =>
        [
            .. Touches(change, others.Where(p => p != one).SelectMany(p => p.Changes), firstOpenMonth, triggerMonths)
        ];

        foreach (ProposalChange change in proposal.Changes)
        {
            List<Touch> touches = TouchesOf(proposal, change, applied);
            foreach (Proposal other in applied)
            {
                if (change.Kind == ProposalChangeKind.TriggerChange
                    && other.Changes.Any(c => c.Kind == ProposalChangeKind.TriggerChange && c.TriggerId == change.TriggerId)
                    && _triggers.Find(t => t.Id == change.TriggerId) is { } trigger)
                {
                    return new ProposalConflict(other.Id, other.Name, null, null, []) { TriggerId = trigger.Id, TriggerName = trigger.Name };
                }

                List<Touch> theirs = [.. other.Changes.SelectMany(c => TouchesOf(other, c, applied))];
                foreach (Touch touch in touches)
                {
                    List<int> shared =
                    [
                        .. theirs
                            .Where(t => t.LineId == touch.LineId && t.Aspect == touch.Aspect && t.Change != touch.Through && t.Through != touch.Change)
                            .SelectMany(t => t.Months)
                            .Intersect(touch.Months)
                            .Order()
                    ];
                    if (shared.Count > 0 && _lines.Find(l => l.Id == touch.LineId) is { } line)
                    {
                        return new ProposalConflict(other.Id, other.Name, line.Id, line.Name, shared);
                    }
                }
            }
        }

        return FindLoop(proposal, applied, firstOpenMonth);
    }

    // The lines a change touches, with the aspect and the months. Moving a trigger touches every line that follows it, in
    // the open months between where it was and where it goes, also a line that follows it through a change another
    // proposal stages. That change and the move work together, so they never clash with each other
    private IEnumerable<Touch> Touches(
        ProposalChange change,
        IEnumerable<ProposalChange> others,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        if (change.Kind != ProposalChangeKind.TriggerChange)
        {
            IReadOnlyList<int> changed = MonthsChangedBy(change, firstOpenMonth, triggerMonths);
            if (change.LineId is { } lineId && changed.Count > 0)
            {
                yield return new Touch(change, lineId, change.Aspect, changed);
            }

            yield break;
        }

        if (_triggers.Find(t => t.Id == change.TriggerId) is not { } trigger)
        {
            yield break;
        }

        int to = triggerMonths[trigger.Id];
        List<int> between =
        [
            .. Enumerable.Range(Math.Min(trigger.ExpectedMonth, to), Math.Abs(trigger.ExpectedMonth - to)).Where(month => month >= firstOpenMonth)
        ];
        if (between.Count == 0)
        {
            yield break;
        }

        foreach (Line line in _lines)
        {
            if (line.ConditionalChanges.Any(c => c.TriggerId == trigger.Id))
            {
                yield return new Touch(change, line.Id, ProposalChangeAspect.Amounts, between);
            }

            if (line.TriggeredPayers.Any(p => p.TriggerId == trigger.Id))
            {
                yield return new Touch(change, line.Id, ProposalChangeAspect.Payers, between);
            }

            if (line.TriggeredRentalShares.Any(s => s.TriggerId == trigger.Id))
            {
                yield return new Touch(change, line.Id, ProposalChangeAspect.RentalShares, between);
            }
        }

        foreach (ProposalChange follower in others.Where(c => c.LineId is not null && c.TriggerId == trigger.Id))
        {
            yield return new Touch(change, follower.LineId!.Value, follower.Aspect, between, follower);
        }
    }

    // One line a change touches; through the other proposal's change that makes the line follow a moved trigger, if any
    private sealed record Touch(
        ProposalChange Change,
        LineId LineId,
        ProposalChangeAspect Aspect,
        IReadOnlyList<int> Months,
        ProposalChange? Through = null);

    // The month each trigger is expected in, as stored and in the preview. A month that is over keeps the stored one
    private sealed record TriggerPlan(IReadOnlyDictionary<TriggerId, int> Stored, IReadOnlyDictionary<TriggerId, int> Months)
    {
        public IReadOnlyList<TriggerId> Moved { get; } = [.. Stored.Where(t => Months[t.Key] != t.Value).Select(t => t.Key)];
    }

    // The line that would follow itself with the proposal's percentages on top of the plan and the proposals applied
    // before it, though no two change the same line, such as A following B in one and B following A in the other. It
    // names the first proposal that closes the loop, or none when the plan itself does
    private ProposalConflict? FindLoop(Proposal proposal, IReadOnlyList<Proposal> applied, int firstOpenMonth)
    {
        List<LineId> followers =
        [
            .. proposal.Changes
                .Where(c => c.Kind == ProposalChangeKind.PercentageChange && c.Percentage is not null)
                .Select(c => c.LineId!.Value)
        ];
        if (followers.Count == 0 || firstOpenMonth > PlanCalculator.MonthsInYear)
        {
            return null;
        }

        PercentageGraph.Shape? LoopWith(IEnumerable<Proposal> others)
        {
            List<PercentageGraph.Shape> shapes = ShapesWith(others.Append(proposal).SelectMany(p => p.Changes));
            PercentageGraph graph = new(shapes, _payslips);
            return shapes.Find(shape => followers.Contains(shape.LineId) && graph.CycleThrough(shape.LineId) is not null);
        }

        if (LoopWith(applied) is not { } loops)
        {
            return null;
        }

        Proposal? closes = LoopWith([]) is null
            ? applied.Where((_, index) => LoopWith(applied.Take(index + 1)) is not null).First()
            : null;

        return new ProposalConflict(
            closes?.Id,
            closes?.Name,
            loops.LineId,
            loops.Name,
            [.. Enumerable.Range(firstOpenMonth, PlanCalculator.MonthsInYear - firstOpenMonth + 1)],
            IsLoop: true);
    }

    // A line with the changes to it on top of its stored layers. A line that is worked out, from its percentage, as a
    // payslip's net pay or by the home loan, plans that in place of its layers. An
    // override wins in its month either way, and a frozen month keeps what is stored. A line whose percentage is cleared
    // starts from what it plans now as typed amounts
    private PreviewedLine PreviewLine(
        Line line,
        IReadOnlyList<ProposalChange> changes,
        Percentage? percentage,
        Func<int, Money>? workedOut,
        DateOnly currentMonth,
        int firstOpenMonth,
        TriggerPlan triggers)
    {
        IReadOnlyDictionary<TriggerId, int> triggerMonths = triggers.Months;
        LineLayers stored = LayersOf(line);
        LineLayers start = line.Percentage is not null && percentage is null
            ? stored with { Changes = line.TypedFrom(firstOpenMonth), ConditionalChanges = [], YearlyChanges = [], SeasonalVariations = [] }
            : stored;
        LineLayers proposed = WithChanges(start, changes, firstOpenMonth);
        IReadOnlyList<PlannedMonth> open = workedOut is not null
            ? PlanWorkedOut(workedOut, proposed.Overrides, firstOpenMonth)
            : PlanCalculator.Calculate(
                proposed.Changes,
                proposed.YearlyChanges,
                proposed.ConditionalChanges,
                triggerMonths,
                proposed.Overrides,
                proposed.EventAmounts,
                Year,
                currentMonth,
                proposed.SeasonalVariations);
        HashSet<int> changed = [.. changes.Where(c => c.Aspect == ProposalChangeAspect.Amounts).SelectMany(c => MonthsChangedBy(c, firstOpenMonth, triggerMonths))];

        List<PreviewedMonth> months = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            Money storedAmount = StoredAmount(line, month);
            PlannedMonth? planned = open.FirstOrDefault(p => p.Month == month);
            LineLayers layers = planned is null ? stored : proposed;
            Money amount = planned?.Amount ?? storedAmount;
            Money? beneath = planned?.CalculatedAmount ?? line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.CalculatedAmount;
            months.Add(new PreviewedMonth(
                month,
                amount,
                storedAmount,
                layers.Overrides.Any(o => o.Month == month) ? beneath : null,
                PlanCalculator.LayersFor(
                    layers.Changes,
                    layers.YearlyChanges,
                    layers.ConditionalChanges,
                    planned is null ? triggers.Stored : triggerMonths,
                    layers.Overrides,
                    layers.EventAmounts,
                    month,
                    layers.SeasonalVariations,
                    workedOut: planned is null ? null : WorkedOutLayer(line, percentage, month)),
                changed.Contains(month) || amount != storedAmount));
        }

        return new PreviewedLine(line.Id, null, line.CategoryId, line.Name, line.Direction, line.LineType, months)
        {
            Percentage = percentage,
            Payers = changes.Count > 0 || line.TriggeredPayers.Any(p => triggers.Moved.Contains(p.TriggerId))
                ? PreviewPayers(line, line.Payers, changes, firstOpenMonth, triggers)
                : [],
            TriggeredPayerChanges = WithTriggeredPayers(line.TriggeredPayerChanges, changes),
            TriggeredRentalShares = WithTriggeredShares(line.TriggeredRentalShares, changes),
            YearlyChanges = proposed.YearlyChanges,
            SeasonalVariations = proposed.SeasonalVariations,
            ConditionalChanges = proposed.ConditionalChanges,
            RentalShares = PreviewRentalShares(line, changes, firstOpenMonth, triggers)
        };
    }

    private static LineLayers LayersOf(Line line) => new(
        line.Changes,
        line.ConditionalChanges,
        line.LineType == LineType.Event ? line.EventAmounts : null,
        line.Overrides,
        line.YearlyChanges,
        line.SeasonalVariations);

    // The layer that takes the place of a line's typed ones in an open month; nothing when it plans typed amounts
    private PlanLayer? WorkedOutLayer(Line line, Percentage? percentage, int month) =>
        HomeLoan is { } loan && loan.WorksOut(line.Id, new DateOnly(Year, month, 1)) ? PlanLayer.HomeLoan
        : FollowsKnownTax(line.Id) ? PlanLayer.WorkedOut
        : PackageUsing(line.Id) is { } package ? package.WorksOut(line.Id, month) ? PlanLayer.WorkedOut : null
        : percentage is not null ? PlanLayer.Percentage
        : null;

    // What a line of the plan is worked out at for a month, the home loan's interest and capital from its months, and
    // the cash and the funds of a package from the package
    private Func<int, Money>? WorkedOut(
        Line line,
        Percentage? percentage,
        Func<LineId, int, Money> amountOf,
        Lazy<IReadOnlyList<HomeLoanMonth>> loanMonths) =>
        HomeLoan is { } loan && loan.WorksOut(line.Id)
            ? WorkedOutByHomeLoan(loan, line, loanMonths.Value)
            : PackageUsing(line.Id) is { } package
            ? WorkedOutByPackage(package, line, amountOf)
            : WorkedOut(line.Id, percentage, amountOf);

    // What a line that isn't typed plans for a month, as a replan works it out: net pay from its payslip's lines, tax
    // from its payslip's last known tax, or a percentage of its base. Nothing for a line that plans its own layers
    private Func<int, Money>? WorkedOut(LineId lineId, Percentage? percentage, Func<LineId, int, Money> amountOf)
    {
        if (_payslips.Find(p => p.NetPayLineId == lineId) is { } ownNetPay)
        {
            return month => PayslipCalculator.NetPay(PayslipLinesFor(ownNetPay, month, amountOf));
        }

        if (_payslips.Find(p => p.KnownTaxLineId == lineId) is { } taxed)
        {
            return month => TaxFor(taxed, month, amountOf);
        }

        return percentage is not null
            ? month => PayslipCalculator.PercentOf(percentage.Rate, BaseAmountFor(percentage, month, amountOf))
            : null;
    }

    private static List<PlannedMonth> PlanWorkedOut(Func<int, Money> workedOut, IReadOnlyCollection<Override> overrides, int firstOpenMonth)
    {
        List<PlannedMonth> open = [];
        for (int month = firstOpenMonth; month <= PlanCalculator.MonthsInYear; month++)
        {
            Money calculated = workedOut(month);
            open.Add(new PlannedMonth(month, overrides.FirstOrDefault(o => o.Month == month)?.Amount ?? calculated, calculated));
        }

        return open;
    }

    // Who pays in each month with the who-pays changes on top of the stored splits: a change replaces the dated split
    // starting in its month, a commit starts one staged earlier in the first open month, and a split stands until a
    // later one. Triggered splits, the line's own and the staged ones added after them, start in their trigger's month and
    // beat a dated one of the same month. A new line has no splits of its own. A
    // month is proposed when a change's split pays in it, or when a moved trigger leaves someone else paying
    private static List<ProposedPayers> PreviewPayers(
        Line? line,
        IReadOnlyList<Payer> original,
        IReadOnlyList<ProposalChange> changes,
        int firstOpenMonth,
        TriggerPlan triggers)
    {
        HashSet<Guid> staged = [.. changes.Select(c => c.Id.Value)];
        ILookup<bool, TriggeredPayerChange> triggered = WithTriggeredPayers(line?.TriggeredPayerChanges ?? [], changes).ToLookup(c => staged.Contains(c.Id.Value));
        List<(Line.PayerStart Start, bool Proposed)> starts =
        [
            .. Line.StartsOf(line?.PayerChanges ?? [], triggered[false], triggers.Months).Select(start => (start, false)),
            .. Line.StartsOf([], triggered[true], triggers.Months).Select(start => (start, true))
        ];
        foreach (ProposalChange change in changes.Where(c => c.Kind == ProposalChangeKind.PayersChange).OrderBy(c => c.Month).ThenBy(c => c.Position))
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
            IReadOnlyList<Payer> stored = line?.PayersFor(month, triggers.Stored) ?? [.. original.Select(payer => payer with { })];
            if (month < firstOpenMonth)
            {
                months.Add(new ProposedPayers(month, stored, false));
                continue;
            }

            (Line.PayerStart Start, bool Proposed)? latest = starts
                .Where(s => s.Start.Month <= month)
                .OrderByDescending(s => s.Start.Month)
                .ThenByDescending(s => s.Start.Tier)
                .ThenByDescending(s => s.Start.Sequence)
                .Select(s => ((Line.PayerStart, bool)?)s)
                .FirstOrDefault();
            IReadOnlyList<Payer> payers = latest?.Start.Payers ?? original;
            months.Add(new ProposedPayers(month, payers, latest is { Proposed: true } || !payers.ToHashSet().SetEquals(stored)));
        }

        return months;
    }

    // How much of a line, of the plan or new, each rental unit carries in each month with the rental shares staged for it
    // on top of its own. Nothing when none is staged and no trigger they follow moves, so the stored shares stand
    private static List<ProposedRentalShares> PreviewRentalShares(
        Line? line,
        IReadOnlyList<ProposalChange> changes,
        int firstOpenMonth,
        TriggerPlan triggers)
    {
        if (!changes.Any(c => c.Aspect == ProposalChangeAspect.RentalShares)
            && line?.TriggeredRentalShares.Any(s => triggers.Moved.Contains(s.TriggerId)) != true)
        {
            return [];
        }

        List<RentalShare> dated = WithShares(line?.RentalShares ?? [], changes, firstOpenMonth);
        List<TriggeredRentalShare> triggered = WithTriggeredShares(line?.TriggeredRentalShares ?? [], changes);

        return
        [
            .. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => new ProposedRentalShares(
                month,
                line is not null
                    ? month < firstOpenMonth
                        ? line.RentalSharesIn(month, dated, line.TriggeredRentalShares, triggers.Stored)
                        : line.RentalSharesIn(month, dated, triggered, triggers.Months)
                    :
                    [
                        .. dated.Select(share => share.RentalUnitId)
                            .Concat(triggered.Select(share => share.RentalUnitId))
                            .Distinct()
                            .Select(unit => new RentalUnitShare(unit, Line.ShareIn(dated, month < firstOpenMonth ? [] : triggered, triggers.Months, unit, month)))
                            .Where(share => share.Percent != 0m)
                    ]))
        ];
    }

    private PreviewedLine PreviewNewLine(
        Proposal proposal,
        ProposalChange newLine,
        Percentage? percentage,
        Func<LineId, int, Money> amountOf,
        DateOnly currentMonth,
        int firstOpenMonth,
        IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        Money zero = Money.Zero(PlanCalculator.Currency);
        LineId id = newLine.NewLineId!.Value;
        LineType lineType = newLine.LineType!.Value;
        List<ProposalChange> changes = [.. proposal.Changes.Where(c => c.LineId == id)];
        LineLayers proposed = WithChanges(new LineLayers([], [], lineType == LineType.Event ? [] : null, [], [], []), changes, firstOpenMonth);
        IReadOnlyList<PlannedMonth> open = WorkedOut(id, percentage, amountOf) is { } workedOut
            ? PlanWorkedOut(workedOut, proposed.Overrides, firstOpenMonth)
            : PlanCalculator.Calculate(
                proposed.Changes,
                proposed.YearlyChanges,
                proposed.ConditionalChanges,
                triggerMonths,
                proposed.Overrides,
                proposed.EventAmounts,
                Year,
                currentMonth,
                proposed.SeasonalVariations);

        // A new line is all proposal: every open month is new, and a frozen month plans nothing
        List<PreviewedMonth> months = [];
        for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
        {
            PlannedMonth? planned = open.FirstOrDefault(p => p.Month == month);
            months.Add(new PreviewedMonth(
                month,
                planned?.Amount ?? zero,
                zero,
                planned is not null && proposed.Overrides.Any(o => o.Month == month) ? planned.CalculatedAmount : null,
                planned is null
                    ? []
                    : PlanCalculator.LayersFor(
                        proposed.Changes,
                        proposed.YearlyChanges,
                        proposed.ConditionalChanges,
                        triggerMonths,
                        proposed.Overrides,
                        proposed.EventAmounts,
                        month,
                        proposed.SeasonalVariations,
                        workedOut: percentage is null ? null : PlanLayer.Percentage),
                planned is not null));
        }

        TriggerPlan triggers = new(triggerMonths, triggerMonths);

        return new PreviewedLine(
            id,
            proposal.Id,
            newLine.CategoryId!.Value,
            newLine.LineName!,
            newLine.Direction!.Value,
            lineType,
            months)
        {
            Percentage = percentage,
            Payers = PreviewPayers(null, newLine.Payers, changes, firstOpenMonth, triggers),
            TriggeredPayerChanges = WithTriggeredPayers([], changes),
            TriggeredRentalShares = WithTriggeredShares([], changes),
            YearlyChanges = proposed.YearlyChanges,
            SeasonalVariations = proposed.SeasonalVariations,
            ConditionalChanges = proposed.ConditionalChanges,
            RentalShares = PreviewRentalShares(null, changes, firstOpenMonth, triggers)
        };
    }

    // The stored layers a proposal changes, with its changes on top and nothing stored touched: a dated change at the
    // month a commit would start it in, replacing one stored there, an event amount or an override replacing the
    // month's, and a yearly change, a seasonal variation or a conditional change beside the stored ones. Each of those keeps
    // the change's ID. What the proposal removes is left out first, except an amount of a month that has since frozen
    private static LineLayers WithChanges(LineLayers stored, IReadOnlyList<ProposalChange> changes, int firstOpenMonth)
    {
        HashSet<RemovedChange> removed = [.. changes.Where(c => c.Removes is not null).Select(c => c.Removes!)];
        bool Kept(ProposalChangeKind kind, Guid id) => !removed.Contains(RemovedChange.WithId(kind, id));
        bool KeptIn(ProposalChangeKind kind, int month) => month < firstOpenMonth || !removed.Contains(RemovedChange.InMonth(kind, month));

        Dictionary<int, DatedChange> dated = stored.Changes.ToDictionary(c => c.Month, c => new DatedChange(c.Month, c.Amount));
        List<ConditionalChange> conditional = [.. stored.ConditionalChanges.Where(c => Kept(ProposalChangeKind.ConditionalChange, c.Id.Value))];
        List<YearlyChange> yearly = [.. stored.YearlyChanges.Where(y => Kept(ProposalChangeKind.YearlyChange, y.Id.Value))];
        List<SeasonalVariation> seasonal = [.. stored.SeasonalVariations.Where(v => Kept(ProposalChangeKind.SeasonalVariation, v.Id.Value))];
        Dictionary<int, Override> overrides = stored.Overrides
            .Where(o => KeptIn(ProposalChangeKind.Override, o.Month))
            .ToDictionary(o => o.Month, o => new Override(o.Month, o.Amount));
        Dictionary<int, EventAmount>? events = stored.EventAmounts?
            .Where(e => KeptIn(ProposalChangeKind.EventAmount, e.Month))
            .ToDictionary(e => e.Month, e => new EventAmount(e.Month, e.Amount));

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
                case ProposalChangeKind.Override when change.Month >= firstOpenMonth:
                    overrides[change.Month!.Value] = new Override(change.Month.Value, change.Amount!.Value);
                    break;
                case ProposalChangeKind.YearlyChange:
                    yearly.Add(new YearlyChange(
                        new YearlyChangeId(change.Id.Value),
                        Math.Max(change.Month!.Value, firstOpenMonth),
                        change.Percent,
                        change.Amount));
                    break;
                case ProposalChangeKind.SeasonalVariation when change.Months!.Any(month => month >= firstOpenMonth):
                    seasonal.Add(new SeasonalVariation(
                        new SeasonalVariationId(change.Id.Value),
                        change.Months!,
                        firstOpenMonth,
                        change.Percent,
                        change.Amount));
                    break;
                case ProposalChangeKind.ConditionalChange:
                    conditional.Add(new ConditionalChange(
                        new ConditionalChangeId(change.Id.Value),
                        change.TriggerId!.Value,
                        change.Percent,
                        change.Amount));
                    break;
            }
        }

        return new LineLayers([.. dated.Values], conditional, events?.Values.ToList(), [.. overrides.Values], yearly, seasonal);
    }

    private sealed record LineLayers(
        IReadOnlyCollection<DatedChange> Changes,
        IReadOnlyCollection<ConditionalChange> ConditionalChanges,
        IReadOnlyCollection<EventAmount>? EventAmounts,
        IReadOnlyCollection<Override> Overrides,
        IReadOnlyCollection<YearlyChange> YearlyChanges,
        IReadOnlyCollection<SeasonalVariation> SeasonalVariations);
}
