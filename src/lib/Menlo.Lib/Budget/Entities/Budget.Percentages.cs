using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's percentage lines: lines that plan a percentage of another line, or of a payslip's gross, each month.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Sets, changes or clears a line's percentage. With one, the line plans its rate times what its base plans each
    /// month, an override still winning in its month, and is recalculated from the current month to December, with every
    /// line that follows it and net pay. Cleared, the line plans what it planned beneath any override as typed amounts
    /// from the current month, so its plan doesn't move, and takes typed amounts again. Months before the current month
    /// are frozen and keep what they planned. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="percentage">The percentage, or <see langword="null"/> to clear it.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The line, or why it was refused: the budget has no such line, or no such line or payslip as its base,
    /// the line is an event line, a payslip's net pay, a tax worked out from a known tax, the cash or a fund of a package, or the pay of an hourly rate, or the base follows the line, directly or through others.</returns>
    public Result<Line, BudgetError> SetPercentage(LineId lineId, Percentage? percentage, DateOnly currentMonth)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (CheckPercentage(line, percentage, line.LineType, line.PayslipId, line.PayslipKind) is { } problem)
        {
            return problem;
        }

        if (percentage == line.Percentage)
        {
            return line;
        }

        ApplyPercentage(line, percentage, currentMonth);

        return line;
    }

    /// <summary>
    /// Whether a line may follow a base: the same rules <see cref="SetPercentage"/> applies to the base and the line
    /// (the line can't be an event line or a payslip's net pay, and the base can't follow it, directly or through
    /// others). The rate isn't looked at.
    /// </summary>
    /// <param name="lineId">The line that would follow.</param>
    /// <param name="base">What it would follow.</param>
    public bool CanFollow(LineId lineId, PercentageBase @base)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        return line is not null
            && Percentage.Create(0m, @base) is { IsSuccess: true } percentage
            && CheckPercentage(line, percentage.Value, line.LineType, line.PayslipId, line.PayslipKind) is null;
    }

    /// <summary>
    /// What a line would plan in a month if it followed a percentage, without changing the budget.
    /// </summary>
    /// <param name="lineId">The line that would follow.</param>
    /// <param name="percentage">The percentage it would follow.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <returns>The rate of what the base plans that month, rounded to the cent, or why the line can't follow it.</returns>
    public Result<Money, BudgetError> PreviewPercentage(LineId lineId, Percentage percentage, int month)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (CheckPercentage(line, percentage, line.LineType, line.PayslipId, line.PayslipKind) is { } problem)
        {
            return problem;
        }

        return PayslipCalculator.PercentOf(percentage.Rate, BaseAmountFor(percentage, month, StoredAmount));
    }

    /// <summary>
    /// Whether a line may follow a base in a proposal: <see cref="CanFollow"/> with the proposal's percentages and new
    /// lines on top of the plan.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line that would follow, or a new line staged in the proposal.</param>
    /// <param name="base">What it would follow.</param>
    public bool CanFollowIn(ProposalId proposalId, LineId lineId, PercentageBase @base) =>
        _proposals.Find(p => p.Id == proposalId) is { } proposal
        && Percentage.Create(0m, @base) is { IsSuccess: true } percentage
        && StagedPercentageProblem(proposal.Changes, lineId, percentage.Value) is null;

    /// <summary>
    /// What a line would plan in a month if it followed a percentage in a proposal, with the proposal's other changes
    /// previewed. Nothing in the budget changes.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line that would follow, or a new line staged in the proposal.</param>
    /// <param name="percentage">The percentage it would follow.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The rate of what the base is previewed at that month, rounded to the cent, or why the line can't follow
    /// it.</returns>
    public Result<Money, BudgetError> PreviewPercentageIn(
        ProposalId proposalId,
        LineId lineId,
        Percentage percentage,
        int month,
        DateOnly currentMonth)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        if (StagedPercentageProblem(proposal.Changes, lineId, percentage) is { } problem)
        {
            return problem;
        }

        Result<PlanPreview, BudgetError> previewed = Preview([proposal], currentMonth);
        if (previewed.IsFailure)
        {
            return previewed.Error;
        }

        Dictionary<LineId, PreviewedLine> shown = previewed.Value.Lines.ToDictionary(l => l.Id);

        return PayslipCalculator.PercentOf(
            percentage.Rate,
            BaseAmountFor(percentage, month, (id, m) => shown.TryGetValue(id, out PreviewedLine? line) ? line.Months[m - 1].Amount : StoredAmount(id, m)));
    }

    // Puts a percentage on a line, or clears it, and recalculates what follows. The rules were checked
    private void ApplyPercentage(Line line, Percentage? percentage, DateOnly currentMonth)
    {
        if (percentage is null)
        {
            line.TypeOpenMonths(BudgetCalendar.FirstOpenMonth(Year, currentMonth));
        }

        line.SetPercentage(percentage);
        TakeOutSpentRemovals();
        Replan(line, currentMonth);
        AddDomainEvent(new LinePercentageChangedEvent(Id, line.Id, percentage));
    }

    // Why a line that is, or becomes, the type given and on the payslip with the kind given can't have the percentage; nothing when it can
    private BudgetError? CheckPercentage(Line line, Percentage? percentage, LineType lineType, PayslipId? payslipId, PayslipKind? kind, bool? isTaxed = null)
    {
        if (percentage is null)
        {
            return null;
        }

        PercentageGraph.Shape asChanged = ShapeOf(line) with
        {
            PayslipId = payslipId,
            PayslipKind = kind,
            Percentage = percentage,
            IsTaxed = isTaxed ?? line.IsTaxed
        };
        return PercentageProblem(asChanged, lineType, [.. _lines.Select(l => l.Id == line.Id ? asChanged : ShapeOf(l))]);
    }

    // Why a line can't have the percentage a proposal would give it, with the proposal's other percentages and its new
    // lines on top of the plan; nothing when it can
    private BudgetError? StagedPercentageProblem(IReadOnlyList<ProposalChange> changes, LineId lineId, Percentage percentage)
    {
        List<PercentageGraph.Shape> shapes = ShapesWith(changes);
        int index = shapes.FindIndex(shape => shape.LineId == lineId);
        if (index < 0)
        {
            return new LineNotFoundError(lineId);
        }

        shapes[index] = shapes[index] with { Percentage = percentage };
        LineType lineType = _lines.Find(l => l.Id == lineId)?.LineType ?? changes.First(c => c.NewLineId == lineId).LineType!.Value;

        return PercentageProblem(shapes[index], lineType, shapes);
    }

    // The plan's lines, then the new lines of the changes given, each with the percentage those changes leave it with
    private List<PercentageGraph.Shape> ShapesWith(IEnumerable<ProposalChange> changes)
    {
        List<PercentageGraph.Shape> shapes = [.. _lines.Select(ShapeOf)];
        List<ProposalChange> staged = [.. changes];
        shapes.AddRange(staged
            .Where(c => c.Kind == ProposalChangeKind.NewLine)
            .Select(c => new PercentageGraph.Shape(c.NewLineId!.Value, c.LineName!, null, null, null)));
        foreach (ProposalChange change in staged.Where(c => c.Kind == ProposalChangeKind.PercentageChange))
        {
            int index = shapes.FindIndex(shape => shape.LineId == change.LineId);

            // One staged before the home loan, a known tax, a package or an hourly rate took the line over is left out, as its commit is refused
            if (index >= 0 && !IsWorkedOutByHomeLoan(shapes[index].LineId) && !shapes[index].FollowsTaxableIncome && !shapes[index].FollowsPay)
            {
                shapes[index] = shapes[index] with { Percentage = change.Percentage };
            }
        }

        return shapes;
    }

    // Why a line takes no typed changes in a proposal: the home loan, a known tax, a package or an hourly rate works it out, or the proposal leaves it with
    // a percentage, the one it stages or else the plan's own. Nothing when it takes them
    private BudgetError? WorkedOutProblem(IReadOnlyList<ProposalChange> changes, LineId lineId)
    {
        if (IsWorkedOutByHomeLoan(lineId))
        {
            return new LineIsWorkedOutByHomeLoanError(lineId);
        }

        if (FollowsKnownTax(lineId))
        {
            return new LineFollowsKnownTaxError(lineId);
        }

        if (PayUsing(lineId) is { } pay)
        {
            return pay.Refusal(lineId);
        }

        bool calculated = changes.FirstOrDefault(c => c.Kind == ProposalChangeKind.PercentageChange && c.LineId == lineId) is { } staged
            ? staged.Percentage is not null
            : _lines.Find(l => l.Id == lineId)?.Percentage is not null;

        return calculated ? new LineIsCalculatedError(lineId) : null;
    }

    // Why a line can't have the percentage its shape has, among the lines given
    private BudgetError? PercentageProblem(PercentageGraph.Shape line, LineType lineType, IReadOnlyList<PercentageGraph.Shape> shapes)
    {
        if (IsWorkedOutByHomeLoan(line.LineId))
        {
            return new LineIsWorkedOutByHomeLoanError(line.LineId);
        }

        PercentageBase @base = line.Percentage!.Base;
        if (@base.LineId is { } baseLineId && !shapes.Any(l => l.LineId == baseLineId))
        {
            return new LineNotFoundError(baseLineId);
        }

        if (@base.PayslipId is { } basePayslipId && !_payslips.Exists(p => p.Id == basePayslipId))
        {
            return new PayslipNotFoundError(basePayslipId);
        }

        if (lineType == LineType.Event)
        {
            return new EventLineCannotFollowError(line.LineId);
        }

        if (_payslips.Exists(p => p.NetPayLineId == line.LineId))
        {
            return new NetPayCannotFollowError(line.LineId);
        }

        if (line.FollowsTaxableIncome)
        {
            return new LineFollowsKnownTaxError(line.LineId);
        }

        if (PayUsing(line.LineId) is { } pay)
        {
            return pay.Refusal(line.LineId);
        }

        return CycleProblem(line, shapes);
    }

    // A chain from the line, as it would be, back to itself, named: "Net pay follows Tithe, so Tithe can't follow Net pay."
    private PercentageCycleError? CycleProblem(PercentageGraph.Shape line, IReadOnlyList<PercentageGraph.Shape> shapes)
    {
        IReadOnlyList<string>? chain = new PercentageGraph(shapes, _payslips).CycleThrough(line.LineId);
        if (chain is null)
        {
            return null;
        }

        if (chain.Count == 1)
        {
            return new PercentageCycleError(line.LineId, $"{line.Name} can't follow itself.");
        }

        string follows = string.Join(", ", chain.Take(chain.Count - 1).Select((name, i) => $"{name} follows {chain[i + 1]}"));
        return new PercentageCycleError(line.LineId, $"{follows}, so {line.Name} can't follow {chain[0]}.");
    }

    // The parts of a line of the plan that decide what its amount follows
    private PercentageGraph.Shape ShapeOf(Line line)
    {
        WorkedOutPay? pay = PayUsing(line.Id);
        return new(line.Id, line.Name, line.PayslipId, line.PayslipKind, line.Percentage)
        {
            IsTaxed = line.IsTaxed,
            FollowsTaxableIncome = FollowsKnownTax(line.Id),
            FollowsPay = pay is not null,
            ExtraPayments = IsWorkedOutByHomeLoan(line.Id) ? HomeLoan!.ExtraPaymentsLineId : null,
            Funds = pay is PackagePay package && package.CashLineId == line.Id ? [.. package.Funds.Select(fund => fund.LineId)] : []
        };
    }

    // What the plan's lines follow now
    private PercentageGraph Graph() => new([.. _lines.Select(ShapeOf)], _payslips);

    // The lines that follow a line, or a payslip's gross, as a refusal that names them; nothing when none do
    private LineHasFollowersError? FollowersProblem(Line? line, Payslip? payslip)
    {
        IReadOnlyList<PercentageGraph.Shape> followers = Graph()
            .FollowersOf(line?.Id, payslip?.Id)
            .Where(f => f.LineId != line?.Id)
            .ToList();
        if (followers.Count == 0)
        {
            return null;
        }

        string followed = line?.Name ?? $"{payslip!.Name} gross";
        string names = followers.Count == 1
            ? followers[0].Name
            : string.Join(", ", followers.Take(followers.Count - 1).Select(f => f.Name)) + " and " + followers[^1].Name;
        string message = followers.Count == 1
            ? $"{names} follows {followed}. Change or clear its percentage first."
            : $"{names} follow {followed}. Change or clear their percentages first.";

        return new LineHasFollowersError([.. followers.Select(f => f.LineId)], message);
    }
}
