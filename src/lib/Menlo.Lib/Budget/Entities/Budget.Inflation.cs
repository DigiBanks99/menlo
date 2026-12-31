using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's lines that follow inflation: year copy raises them in January, and they are planned again when the
/// inflation of that January changes.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Chooses whether a line follows inflation. No amount of this year changes: it counts when next year's budget is
    /// made, and every year after that. Nothing changes when it is refused.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="follows">Whether it follows inflation.</param>
    /// <returns>The line, or why it was refused: the budget has no such line, or the line can't follow inflation
    /// (<see cref="CanFollowInflation"/>).</returns>
    public Result<Line, BudgetError> FollowInflation(LineId lineId, bool follows)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (follows && !CanFollowInflation(line))
        {
            return new LineCannotFollowInflationError(lineId);
        }

        SetFollowsInflation(line, follows);

        return line;
    }

    /// <summary>
    /// Whether a line can follow inflation. One that Menlo works out can't, since it follows something else: a percentage
    /// line, a payslip's net pay, a tax worked out from the last known tax, the cash and the funds of a package, the pay of an hourly rate, and the home loan's interest and capital.
    /// </summary>
    /// <param name="line">A line of this budget.</param>
    public bool CanFollowInflation(Line line) =>
        line.Percentage is null && !IsWorkedOutByHomeLoan(line.Id) && !FollowsKnownTax(line.Id) && !FollowsPay(line.Id) && !_payslips.Exists(p => p.NetPayLineId == line.Id);

    /// <summary>
    /// Shows what year copy would do to each line that can follow inflation, with the triggers as this budget records them.
    /// Nothing changes.
    /// </summary>
    /// <param name="inflation">The inflation that counts on 1 January of next year, or <see langword="null"/> when there is
    /// no figure.</param>
    /// <returns>The lines, in the order this budget holds them.</returns>
    public IReadOnlyList<InflationPreview> PreviewInflation(decimal? inflation)
    {
        HashSet<TriggerId> happened = [.. _triggers.Where(t => t.State == TriggerState.Realized).Select(t => t.Id)];

        return [.. _lines.Where(CanFollowInflation).Select(line => line.PreviewInflation(inflation, happened, TriggerMonths))];
    }

    /// <summary>
    /// Gives the lines raised at year copy another percentage, or none, from the amount before the rise, and plans the open
    /// months again with the lines that follow them. A line that followed inflation then is raised, whether or not there
    /// was a figure or it still follows. A frozen month, a typed amount and an override stay. Nothing changes in a year
    /// that is over.
    /// </summary>
    /// <param name="percent">The inflation that counts on 1 January of this budget's year, or <see langword="null"/> when
    /// there is no figure.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="yearBefore">What the same correction did to the budget this one was copied from. The lines raised in
    /// both start again from what that one now ends its year with.</param>
    /// <returns>What changed in the plan.</returns>
    public AppliedInflation ApplyInflation(decimal? percent, DateOnly currentMonth, AppliedInflation? yearBefore = null)
    {
        if (BudgetCalendar.FirstOpenMonth(Year, currentMonth) > PlanCalculator.MonthsInYear)
        {
            return new AppliedInflation(Year, 0, Money.Zero(PlanCalculator.Currency), []);
        }

        IReadOnlyDictionary<TriggerId, int> triggerMonths = TriggerMonths;
        Dictionary<FoldedTriggerId, int> foldedMonths = _foldedTriggers.ToDictionary(f => f.Id, f => f.ExpectedMonth);
        Dictionary<LineId, CorrectedLine> corrected = yearBefore?.Lines.ToDictionary(line => line.LineId) ?? [];
        Dictionary<LineId, Dictionary<int, Money>> planned = _lines.ToDictionary(
            line => line.Id,
            line => line.PlannedAmounts.ToDictionary(p => p.Month, p => p.Amount));

        List<CorrectedLine> lines = [];
        foreach (Line line in _lines)
        {
            if (line.AsRaised(triggerMonths) is not { } before)
            {
                continue;
            }

            bool moved = line.CopiedFromLineId is { } source
                && corrected.TryGetValue(source, out CorrectedLine? from)
                && line.StartAgainFrom(from.Before, from.After, foldedMonths);
            if (line.RaiseAgain(percent) || moved)
            {
                lines.Add(new CorrectedLine(line.Id, before, line.AsRaised(triggerMonths)!));
            }
        }

        if (lines.Count == 0)
        {
            return new AppliedInflation(Year, 0, Money.Zero(PlanCalculator.Currency), []);
        }

        foreach (LineId lineId in Graph().FollowersInOrder(WithHomeLoanLines([.. lines.Select(line => line.LineId)]), includeRoots: true))
        {
            ReplanOne(_lines.Find(l => l.Id == lineId)!, currentMonth);
        }

        AddDomainEvent(new InflationAppliedEvent(Id, percent, [.. lines.Select(line => line.LineId)]));

        List<(Line Line, decimal Difference)> changed =
        [
            .. _lines
                .Where(line => line.PlannedAmounts.Any(p => p.Amount != planned[line.Id].GetValueOrDefault(p.Month)))
                .Select(line => (line, line.PlannedAmounts.Sum(p => p.Amount.Amount) - planned[line.Id].Values.Sum(amount => amount.Amount)))
        ];

        // A payslip counts by its net pay, as in the budget's totals
        decimal difference = changed
            .Where(line => line.Line.PayslipId is null)
            .Sum(line => line.Line.Direction == LineDirection.Expense ? line.Difference : -line.Difference);

        return new AppliedInflation(Year, changed.Count, Money.Create(difference, PlanCalculator.Currency).Value, lines);
    }

    private void SetFollowsInflation(Line line, bool follows)
    {
        if (line.FollowsInflation == follows)
        {
            return;
        }

        line.FollowInflation(follows);
        AddDomainEvent(new LineInflationChangedEvent(Id, line.Id, follows));
    }

    // Why the lines chosen on the checklist can't all follow inflation; nothing when they can
    private BudgetError? InflationProblem(IEnumerable<LineId> chosen)
    {
        foreach (LineId lineId in chosen)
        {
            Line? line = _lines.Find(l => l.Id == lineId);
            if (line is null)
            {
                return new LineNotFoundError(lineId);
            }

            if (!CanFollowInflation(line))
            {
                return new LineCannotFollowInflationError(lineId);
            }
        }

        return null;
    }
}

/// <summary>
/// What following inflation would do to a line at year copy.
/// </summary>
/// <param name="Line">The line.</param>
/// <param name="Amount">What it starts from: its December baseline, or the total of an event line's amounts.</param>
/// <param name="Raised">That amount after the rise, each of an event line's amounts raised by itself.</param>
public sealed record InflationPreview(Line Line, Money Amount, Money Raised);
