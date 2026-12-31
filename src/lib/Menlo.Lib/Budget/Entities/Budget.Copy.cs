using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Year copy: next year's budget, made from this one.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Makes next year's budget from this one. It has the same categories, set up where these are, and the same lines,
    /// each pointing back at the line it came from. A line's baseline is its December baseline here, with every dated
    /// change applied, from January, and all twelve months are planned at it: next year is entirely open. Payslips
    /// carry with their lines. Proposals carry with their changes, except their overrides. Overrides and actuals stay behind. This budget doesn't change, except that
    /// it remembers which lines were chosen to follow inflation. Whether next year
    /// already has a budget is checked where budgets are stored, since one budget can't see the others.
    /// </summary>
    /// <remarks>
    /// Triggers are decided by the checklist. A trigger that has happened is folded into the baseline: its conditional
    /// changes become part of next year's baseline and the trigger doesn't carry. A trigger still expected carries
    /// with its conditional changes, in the same month, or in January when its month has passed. A trigger the
    /// choices leave out keeps what the budget records of it.
    /// The home loan carries with its lines, whatever the choices say about them, and starts with what is owed at the end of
    /// December. One that is paid off by then doesn't carry, and its lines are copied as any others.
    /// </remarks>
    /// <param name="triggerChoices">Which triggers have happened, from the checklist; <see langword="null"/> for none.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>. A trigger expected
    /// in a month before it has passed. When omitted, no month has passed.</param>
    /// <param name="eventLineChoices">Which event lines to keep, from the checklist; <see langword="null"/> for none.
    /// An event line the choices leave out is kept. A kept event line carries its amounts, in the same months.</param>
    /// <param name="dismissZeroLines">Whether to dismiss the lines planned at R0 in every month of this year. An event line
    /// isn't one of them: its own choice decides it. A payslip's net pay line and the lines its package or hourly rate works out aren't either, since
    /// the payslip stands on them.</param>
    /// <param name="inflation">The inflation that counts on 1 January of next year, or <see langword="null"/> when there is
    /// no figure. The lines that follow inflation are raised by it, and copied as they are without one.</param>
    /// <param name="inflationLines">The lines that follow inflation, from the checklist: every other line doesn't. The
    /// choice is kept on this year's lines and next year's. <see langword="null"/> when each line keeps its own.</param>
    /// <param name="interestRates">The household's interest rates, for the home loan. When none of them counts on 1 January, or
    /// they are omitted, the loan keeps the rate it ends this year with.</param>
    /// <returns>Next year's budget, or why it can't be made: next year isn't a budget year, a choice names a trigger
    /// the budget doesn't have, a choice names a line that isn't an event line of this budget, or a line chosen to follow
    /// inflation can't.</returns>
    public Result<Budget, BudgetError> CopyToNextYear(
        IReadOnlyCollection<TriggerChoice>? triggerChoices = null,
        DateOnly? currentMonth = null,
        IReadOnlyCollection<EventLineChoice>? eventLineChoices = null,
        bool dismissZeroLines = false,
        decimal? inflation = null,
        IReadOnlyCollection<LineId>? inflationLines = null,
        IReadOnlyCollection<Dated<InterestRate>>? interestRates = null)
    {
        foreach (TriggerChoice choice in triggerChoices ?? [])
        {
            if (!_triggers.Exists(t => t.Id == choice.TriggerId))
            {
                return new TriggerNotFoundError(choice.TriggerId);
            }
        }

        foreach (EventLineChoice choice in eventLineChoices ?? [])
        {
            Line? named = _lines.Find(l => l.Id == choice.LineId);
            if (named is null)
            {
                return new LineNotFoundError(choice.LineId);
            }

            if (named.LineType != LineType.Event)
            {
                return new NotAnEventLineError(choice.LineId);
            }
        }

        if (InflationProblem(inflationLines ?? []) is { } problem)
        {
            return problem;
        }

        // Event lines are kept unless the checklist says to dismiss them
        HashSet<LineId> dismissed = [.. (eventLineChoices ?? []).Where(c => !c.Keep).Select(c => c.LineId)];
        if (dismissZeroLines)
        {
            dismissed.UnionWith(ZeroLines().Select(l => l.Id));
        }

        DateOnly loanMonth = currentMonth ?? new DateOnly(Year, 1, 1);
        HomeLoan? loan = CarriesHomeLoan(loanMonth) ? HomeLoan : null;
        dismissed.RemoveWhere(id => loan?.Uses(id) == true);

        Result<Budget, BudgetError> created = Create(Year + 1);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Budget next = created.Value;
        if (inflationLines is not null)
        {
            HashSet<LineId> chosen = [.. inflationLines];
            _lines.ForEach(line => SetFollowsInflation(line, chosen.Contains(line.Id)));
        }

        // Triggers that have happened fold into the baseline; the rest carry, a passed month moving to January
        Dictionary<TriggerId, bool> happened = _triggers.ToDictionary(t => t.Id, t => t.State == TriggerState.Realized);
        foreach (TriggerChoice choice in triggerChoices ?? [])
        {
            happened[choice.TriggerId] = choice.Realized;
        }

        bool Passed(int month) => currentMonth is { } now && BudgetCalendar.StateOf(Year, month, now) == BudgetMonthState.Frozen;

        Dictionary<TriggerId, (TriggerId Id, int Month)> carried = [];
        foreach (Trigger trigger in _triggers.Where(t => !happened[t.Id]))
        {
            Trigger copy = trigger.CopyToNextYear(next.Id, Passed(trigger.ExpectedMonth) ? 1 : trigger.ExpectedMonth);
            next._triggers.Add(copy);
            carried[trigger.Id] = (copy.Id, copy.ExpectedMonth);
        }

        // Each trigger that has happened is remembered by next year's budget, so it can be put back from there
        Dictionary<TriggerId, FoldedTriggerId> folded = [];
        foreach (Trigger trigger in _triggers.Where(t => happened[t.Id]))
        {
            FoldedTrigger record = FoldedTrigger.Create(next.Id, trigger);
            next._foldedTriggers.Add(record);
            folded[trigger.Id] = record.Id;
        }

        TriggerCopy triggers = new(
            _triggers.Where(t => happened[t.Id]).Select(t => t.Id).ToHashSet(),
            _triggers.ToDictionary(t => t.Id, t => t.ExpectedMonth),
            carried,
            folded);

        // Top-level categories first, so a subcategory's parent has its copy when the subcategory is copied
        Dictionary<CategoryId, CategoryId> categories = [];
        foreach (Category category in _categories.OrderBy(c => c.IsTopLevel ? 0 : 1))
        {
            CategoryId? parentId = category.ParentId is { } parent ? categories[parent] : null;
            Category copy = category.CopyToNextYear(next.Id, parentId);
            next._categories.Add(copy);
            categories[category.Id] = copy.Id;
        }

        // A payslip points at its net pay, and its other lines point at it: net pay is copied first, then the
        // payslips, then the lines that are on them
        Dictionary<LineId, Line> lines = [];
        HashSet<LineId> netPays = [.. _payslips.Select(p => p.NetPayLineId)];
        foreach (Line line in _lines.Where(l => netPays.Contains(l.Id) && !dismissed.Contains(l.Id)))
        {
            lines[line.Id] = line.CopyToNextYear(next.Id, categories[line.CategoryId], payslipId: null, triggers, inflation);
        }

        Dictionary<PayslipId, PayslipId> payslips = [];
        foreach (Payslip payslip in _payslips.Where(p => lines.ContainsKey(p.NetPayLineId)))
        {
            Payslip copy = Payslip.Create(next.Id, payslip.OwnerId, payslip.Name, lines[payslip.NetPayLineId].Id);
            next._payslips.Add(copy);
            payslips[payslip.Id] = copy.Id;
        }

        foreach (Line line in _lines.Where(l => !netPays.Contains(l.Id) && !dismissed.Contains(l.Id)))
        {
            PayslipId? payslipId = line.PayslipId is { } id ? payslips[id] : null;
            lines[line.Id] = line.CopyToNextYear(next.Id, categories[line.CategoryId], payslipId, triggers, inflation, IsWorkedOutByHomeLoan(line.Id) || FollowsKnownTax(line.Id) || FollowsPay(line.Id));
        }

        // In the order this budget holds them
        next._lines.AddRange(_lines.Where(line => lines.ContainsKey(line.Id)).Select(line => lines[line.Id]));

        // A percentage line follows next year's copy of its base, at the same rate, and plans from next year's amounts, which
        // are entirely open. One whose base wasn't copied keeps the amounts it planned in December
        List<Line> workedOut = [];
        foreach (Line line in _lines.Where(l => l.Percentage is not null && lines.ContainsKey(l.Id)))
        {
            Percentage original = line.Percentage!;
            PercentageBase? mapped = original.Base switch
            {
                { LineId: { } baseLine } when lines.TryGetValue(baseLine, out Line? baseCopy) => PercentageBase.OfLine(baseCopy.Id),
                { PayslipId: { } basePayslip } when payslips.TryGetValue(basePayslip, out PayslipId copied) => PercentageBase.OfPayslip(copied),
                _ => null
            };
            if (mapped is null)
            {
                continue;
            }

            lines[line.Id].SetPercentage(Percentage.Create(original.Rate, mapped).Value);
            workedOut.Add(lines[line.Id]);
        }

        // A payslip's latest known tax carries, as the tax of December of last year
        foreach (Payslip payslip in _payslips.Where(p => p.KnownTaxLineId is not null && payslips.ContainsKey(p.Id)))
        {
            if (lines.TryGetValue(payslip.KnownTaxLineId!.Value, out Line? taxCopy))
            {
                KnownTax latest = payslip.KnownTaxes.MaxBy(k => k.Month)!;
                next._payslips.Single(p => p.Id == payslips[payslip.Id])
                    .SetKnownTax(taxCopy.Id, KnownTax.DecemberBefore, latest.Tax, latest.TaxableIncome, latest.TopRate);
                workedOut.Add(taxCopy);
            }
        }

        if (loan is not null)
        {
            next.StartCarriedHomeLoan(this, loan, lines, loanMonth, interestRates ?? []);
        }

        // A payslip's package in December carries, as the package of December of last year, with its funds
        foreach (Payslip payslip in _payslips)
        {
            if (payslip.Package is not { } package || !payslips.TryGetValue(payslip.Id, out PayslipId copiedId))
            {
                continue;
            }

            Payslip payslipCopy = next._payslips.Single(p => p.Id == copiedId);
            payslipCopy.SetPackageLines(lines[package.CashLineId].Id, [.. package.Funds.Select(fund => (lines[fund.LineId].Id, fund.Share))]);
            payslipCopy.SetTypedPackage(TypedPackage.DecemberBefore, package.TypedPackages[^1].Amount);
            workedOut.AddRange([lines[package.CashLineId], .. package.Funds.Select(fund => lines[fund.LineId])]);
        }

        // So does an hourly rate, with the hours of each month
        foreach (Payslip payslip in _payslips)
        {
            if (payslip.Hourly is not { } hourly || !payslips.TryGetValue(payslip.Id, out PayslipId copiedId))
            {
                continue;
            }

            Payslip payslipCopy = next._payslips.Single(p => p.Id == copiedId);
            payslipCopy.SetHourlyLine(lines[hourly.LineId].Id);
            payslipCopy.SetHourlyRate(HourlyRate.DecemberBefore, hourly.Rates[^1].Amount);
            for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
            {
                payslipCopy.SetHours(month, hourly.Hours[month - 1]);
            }

            workedOut.Add(lines[hourly.LineId]);
        }

        if (workedOut.Count > 0)
        {
            DateOnly january = new(next.Year, 1, 1);
            foreach (LineId follower in next.Graph().FollowersInOrder([.. workedOut.Select(l => l.Id)], includeRoots: true))
            {
                next.ReplanOne(next._lines.Find(l => l.Id == follower)!, january);
            }
        }

        // Proposals carry with their changes, naming next year's lines, triggers and categories
        // The agent's suggestions stay with the year they were made for: it makes next year's from next year's actuals
        foreach (Proposal proposal in _proposals.Where(p => !p.IsSuggestion))
        {
            Proposal proposalCopy = proposal.CopyToNextYear(next.Id);
            List<FoldedProposalChange> dismissedByFolding = CarryProposalChanges(
                next.Id, proposal, proposalCopy, _lines.ToDictionary(l => l.Id), lines, payslips, carried.ToDictionary(c => c.Key, c => c.Value.Id), folded, categories, Passed);

            // A proposal that only touched lines dismissed at copy has nothing left to propose. One that only followed
            // triggers that have happened stays, empty, since it is where those changes go back. One that held
            // overrides, which belong to this year alone, stays too
            if (proposal.Changes.Count > 0
                && proposalCopy.Changes.Count == 0
                && dismissedByFolding.Count == 0
                && proposal.Changes.All(c => (c.RemovedKind ?? c.Kind) != ProposalChangeKind.Override))
            {
                continue;
            }

            next._proposals.Add(proposalCopy);
            next._foldedProposalChanges.AddRange(dismissedByFolding);
        }

        next.AddDomainEvent(new BudgetCopiedEvent(next.Id, next.Year, Id));

        return next;
    }

    // Lines planned at R0 in every month of this year. Event lines and net pay lines are decided elsewhere, and
    // the lines a package or an hourly rate works out always carry with it
    private IEnumerable<Line> ZeroLines()
    {
        HashSet<LineId> netPays = [.. _payslips.Select(p => p.NetPayLineId)];
        return _lines.Where(l => l.LineType != LineType.Event
            && !netPays.Contains(l.Id)
            && !FollowsPay(l.Id)
            && l.PlannedAmounts.All(p => p.Amount.Amount == 0m));
    }

    /// <summary>
    /// Gets the lines year copy offers to dismiss because this year plans them at R0 in every month. An event line isn't
    /// one: it is kept or dismissed on its own. A line of a home loan that carries isn't either.
    /// </summary>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    public IReadOnlyList<Line> LinesPlannedAtZeroAllYear(DateOnly currentMonth) =>
        [.. ZeroLines().Where(line => !CarriesWithHomeLoan(line.Id, currentMonth))];

    /// <summary>
    /// Gets the event lines year copy asks to keep or dismiss.
    /// </summary>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    public IReadOnlyList<Line> EventLinesToChoose(DateOnly currentMonth) =>
        [.. _lines.Where(line => line.LineType == LineType.Event && !CarriesWithHomeLoan(line.Id, currentMonth))];

    // A change is carried with next year's copy of what it names. One whose line has gone, or whose trigger has
    // happened and folded into the baseline, has nothing left to change and is dismissed
    // The ones dismissed because their trigger has happened are returned, to be remembered with the proposal copy
    private static List<FoldedProposalChange> CarryProposalChanges(
        BudgetId budgetId,
        Proposal proposal,
        Proposal copy,
        IReadOnlyDictionary<LineId, Line> originals,
        IReadOnlyDictionary<LineId, Line> lines,
        IReadOnlyDictionary<PayslipId, PayslipId> payslips,
        IReadOnlyDictionary<TriggerId, TriggerId> triggers,
        IReadOnlyDictionary<TriggerId, FoldedTriggerId> folded,
        IReadOnlyDictionary<CategoryId, CategoryId> categories,
        Func<int, bool> passed)
    {
        List<FoldedProposalChange> dismissed = [];

        // A new trigger's copy is known by its new change ID, as a new line's is
        Dictionary<TriggerId, ProposalChangeId> newTriggers = proposal.Changes
            .Where(change => change.NewTriggerId is not null)
            .ToDictionary(change => change.NewTriggerId!.Value, _ => ProposalChangeId.NewId());

        // A new line's copy is known by its new change ID, so changes to it are re-pointed once every one has its ID
        Dictionary<LineId, ProposalChangeId> newLines = proposal.Changes
            .Where(change => change.NewLineId is not null)
            .ToDictionary(change => change.NewLineId!.Value, _ => ProposalChangeId.NewId());

        foreach (ProposalChange change in proposal.Changes)
        {
            if (change.Kind == ProposalChangeKind.NewLine)
            {
                ProposalChangeId id = newLines[change.NewLineId!.Value];
                copy.CarryChange(change.CopyToNextYear(copy.Id, null, null, categories[change.CategoryId!.Value], id));
                continue;
            }

            // A month that has passed becomes January, as for the plan's own triggers. A change of a trigger that has
            // happened has no trigger left to change
            if (change.Kind is ProposalChangeKind.NewTrigger or ProposalChangeKind.TriggerChange)
            {
                TriggerId? changed = change.TriggerId is { } own && triggers.TryGetValue(own, out TriggerId copied) ? copied : null;
                if (change.Kind == ProposalChangeKind.NewTrigger || changed is not null)
                {
                    copy.CarryChange(change.CopyToNextYear(
                        copy.Id,
                        null,
                        changed,
                        null,
                        change.NewTriggerId is { } newTrigger ? newTriggers[newTrigger] : ProposalChangeId.NewId(),
                        month: change.Month is { } month && passed(month) ? 1 : null));
                }

                continue;
            }

            // Staged overrides stay behind, as the plan's do
            if (change.Kind == ProposalChangeKind.Override)
            {
                continue;
            }

            // A removal names next year's copy of what it removes, and has nothing left to remove when that isn't carried
            if (change.Removes is { } removes)
            {
                LineId removedFrom = change.LineId!.Value;
                if (lines.TryGetValue(removedFrom, out Line? nextLine)
                    && originals[removedFrom].RemovedOn(removes, nextLine, triggers) is { } carriedRemoval)
                {
                    copy.CarryChange(change.CopyToNextYear(
                        copy.Id, nextLine.Id, null, null, ProposalChangeId.NewId(), removedId: carriedRemoval.Id));
                }

                continue;
            }

            LineId? CarriedLine(LineId id) => newLines.TryGetValue(id, out ProposalChangeId newLine) ? new LineId(newLine.Value)
                : lines.TryGetValue(id, out Line? line) ? line.Id
                : null;

            LineId? carriedLine = CarriedLine(change.LineId!.Value);

            // A percentage follows next year's copy of its base; one whose base isn't carried has nothing to follow
            Percentage? carriedPercentage = null;
            if (change.Percentage is { } percentage)
            {
                PercentageBase? mapped = percentage.Base switch
                {
                    { LineId: { } baseLine } when CarriedLine(baseLine) is { } nextBase => PercentageBase.OfLine(nextBase),
                    { PayslipId: { } basePayslip } when payslips.TryGetValue(basePayslip, out PayslipId copied) => PercentageBase.OfPayslip(copied),
                    _ => null
                };
                if (mapped is null)
                {
                    continue;
                }

                carriedPercentage = Percentage.Restore(percentage.Rate, mapped);
            }

            TriggerId? carriedTrigger = null;
            if (change.TriggerId is { } trigger)
            {
                if (newTriggers.TryGetValue(trigger, out ProposalChangeId stagedTrigger))
                {
                    carriedTrigger = new TriggerId(stagedTrigger.Value);
                }
                else if (triggers.TryGetValue(trigger, out TriggerId nextTrigger))
                {
                    carriedTrigger = nextTrigger;
                }
                else
                {
                    if (carriedLine is { } dismissedTarget && folded.TryGetValue(trigger, out FoldedTriggerId foldedTrigger))
                    {
                        dismissed.Add(FoldedProposalChange.Create(budgetId, copy.Id, dismissedTarget, foldedTrigger, change));
                    }

                    continue;
                }
            }

            if (carriedLine is { } carriedTarget)
            {
                copy.CarryChange(change.CopyToNextYear(copy.Id, carriedTarget, carriedTrigger, null, ProposalChangeId.NewId(), carriedPercentage));
            }
        }

        return dismissed;
    }
}

/// <summary>
/// What year copy decided about a year's triggers.
/// </summary>
/// <param name="Realized">The triggers that have happened, whose conditional changes fold into the baseline.</param>
/// <param name="Months">The month each of the year's triggers is expected in.</param>
/// <param name="Carried">The triggers still expected, each with next year's copy of it and the month that has.</param>
/// <param name="Folded">Next year's record of each trigger that has happened.</param>
internal sealed record TriggerCopy(
    IReadOnlySet<TriggerId> Realized,
    IReadOnlyDictionary<TriggerId, int> Months,
    IReadOnlyDictionary<TriggerId, (TriggerId Id, int Month)> Carried,
    IReadOnlyDictionary<TriggerId, FoldedTriggerId> Folded)
{
    /// <summary>The month of each trigger that has happened, which year copy folds into next year's payers and shares.</summary>
    public IReadOnlyDictionary<TriggerId, int> RealizedMonths { get; } =
        Months.Where(m => Realized.Contains(m.Key)).ToDictionary(m => m.Key, m => m.Value);
}

/// <summary>
/// The checklist's answer for one event line: whether to keep it.
/// </summary>
/// <param name="LineId">The event line.</param>
/// <param name="Keep">Whether next year keeps it, with its amounts in the same months.</param>
public sealed record EventLineChoice(LineId LineId, bool Keep);

/// <summary>
/// The checklist's answer for one trigger: whether it has happened.
/// </summary>
/// <param name="TriggerId">The trigger.</param>
/// <param name="Realized">Whether it has happened.</param>
public sealed record TriggerChoice(TriggerId TriggerId, bool Realized);
