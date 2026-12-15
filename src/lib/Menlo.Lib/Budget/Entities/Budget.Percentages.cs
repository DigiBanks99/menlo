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
    /// the line is an event line or a payslip's net pay, or the base follows the line, directly or through others.</returns>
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

    // Puts a percentage on a line, or clears it, and recalculates what follows. The rules were checked
    private void ApplyPercentage(Line line, Percentage? percentage, DateOnly currentMonth)
    {
        if (percentage is null)
        {
            line.TypeOpenMonths(Year, currentMonth);
        }

        line.SetPercentage(percentage);
        Replan(line, currentMonth);
        AddDomainEvent(new LinePercentageChangedEvent(Id, line.Id, percentage));
    }

    // Why a line that is, or becomes, the type given and on the payslip with the kind given can't have the percentage; nothing when it can
    private BudgetError? CheckPercentage(Line line, Percentage? percentage, LineType lineType, PayslipId? payslipId, PayslipKind? kind)
    {
        if (percentage is null)
        {
            return null;
        }

        if (percentage.Base.LineId is { } baseLineId && !_lines.Exists(l => l.Id == baseLineId))
        {
            return new LineNotFoundError(baseLineId);
        }

        if (percentage.Base.PayslipId is { } basePayslipId && !_payslips.Exists(p => p.Id == basePayslipId))
        {
            return new PayslipNotFoundError(basePayslipId);
        }

        if (lineType == LineType.Event)
        {
            return new EventLineCannotFollowError(line.Id);
        }

        if (_payslips.Exists(p => p.NetPayLineId == line.Id))
        {
            return new NetPayCannotFollowError(line.Id);
        }

        return CycleProblem(line, new PercentageGraph.Shape(line.Id, payslipId, kind, percentage));
    }

    // A chain from the line, as it would be, back to itself, named: "Net pay follows Tithe, so Tithe can't follow Net pay."
    private PercentageCycleError? CycleProblem(Line line, PercentageGraph.Shape asChanged)
    {
        IReadOnlyList<string>? chain = new PercentageGraph(_lines, _payslips, asChanged).CycleThrough(line);
        if (chain is null)
        {
            return null;
        }

        if (chain.Count == 1)
        {
            return new PercentageCycleError(line.Id, $"{line.Name} can't follow itself.");
        }

        string follows = string.Join(", ", chain.Take(chain.Count - 1).Select((name, i) => $"{name} follows {chain[i + 1]}"));
        return new PercentageCycleError(line.Id, $"{follows}, so {line.Name} can't follow {chain[0]}.");
    }

    // The lines that follow a line, or a payslip's gross, as a refusal that names them; nothing when none do
    private LineHasFollowersError? FollowersProblem(Line? line, Payslip? payslip)
    {
        IReadOnlyList<Line> followers = new PercentageGraph(_lines, _payslips)
            .FollowersOf(line?.Id, payslip?.Id)
            .Where(f => f.Id != line?.Id)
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

        return new LineHasFollowersError([.. followers.Select(f => f.Id)], message);
    }
}
