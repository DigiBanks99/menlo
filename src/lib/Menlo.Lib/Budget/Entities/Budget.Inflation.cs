using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's lines that follow inflation: year copy raises them in January.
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
    /// line, a payslip's net pay, a tax worked out from the last known tax, and the home loan's interest and capital.
    /// </summary>
    /// <param name="line">A line of this budget.</param>
    public bool CanFollowInflation(Line line) =>
        line.Percentage is null && !IsWorkedOutByHomeLoan(line.Id) && !FollowsKnownTax(line.Id) && !_payslips.Exists(p => p.NetPayLineId == line.Id);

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
