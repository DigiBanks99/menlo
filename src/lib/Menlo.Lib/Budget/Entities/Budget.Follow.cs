using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The agent's follow suggestions: a dated change that moves a line's plan to what is actually being paid.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Turns a finding into a follow suggestion: a proposal with one dated change from the current month to the line's
    /// recent actual level. The level is the average of the last <see cref="VariableAndProvisionJudge.VariableWindow"/>
    /// completed, recorded months for a variable line or a provision, and the latest completed, recorded month for a
    /// fixed line. The suggestion is offered through <see cref="Suggest"/>, so a line has one open suggestion for each
    /// trigger, the agent replaces its own when the level moved, never one a member has worked on, and never one a
    /// member dismissed until the line is doing worse. The change is then checked through the preview: the suggestion
    /// alone must plan the level in the current month, or it isn't kept.
    /// </summary>
    /// <param name="finding">What the rules pass found.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What came of it, or why it is refused, as <see cref="Suggest"/> refuses. An event line's missed month,
    /// a line the home loan works out, a line that already plans its level, and a year with no open month need no follow, and come back as
    /// <see cref="SuggestionOutcome.NothingToFollow"/>.</returns>
    public Result<SuggestionResult, BudgetError> Follow(Finding finding, Actuals actuals, DateOnly currentMonth)
    {
        Line? line = _lines.Find(l => l.Id == finding.LineId);
        if (line is null)
        {
            return new LineNotFoundError(finding.LineId);
        }

        // The home loan works the line out, so its plan can't move to what is being paid
        if (IsWorkedOutByHomeLoan(line.Id))
        {
            return new SuggestionResult(SuggestionOutcome.NothingToFollow, null);
        }

        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        decimal? level = firstOpenMonth > PlanCalculator.MonthsInYear ? null : RecentLevel(line, finding.Trigger, actuals, currentMonth);
        // Refunds can net a month below zero, and a plan never goes below zero, so there is no level to follow
        if (level is null or < 0)
        {
            return new SuggestionResult(SuggestionOutcome.NothingToFollow, null);
        }

        decimal planned = line.PlannedAmounts.FirstOrDefault(p => p.Month == firstOpenMonth)?.Amount.Amount ?? 0m;
        if (planned == level)
        {
            return new SuggestionResult(SuggestionOutcome.NothingToFollow, null);
        }

        string month = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(firstOpenMonth);
        string name = $"Follow {line.Name} at {FixedAndEventJudge.FormatRand(level.Value)}";
        string reason = $"{finding.Reason} Following it plans {FixedAndEventJudge.FormatRand(level.Value)} a month from {month}, "
            + $"in place of {FixedAndEventJudge.FormatRand(planned)}.";

        Result<SuggestionResult, BudgetError> suggested = Suggest(finding.LineId, finding.Trigger, finding.Band, name, reason);
        if (suggested.IsFailure)
        {
            return suggested;
        }

        // Only a suggestion made or replaced now has nothing staged in it yet
        if (suggested.Value.Outcome is not (SuggestionOutcome.Created or SuggestionOutcome.Replaced))
        {
            return suggested;
        }

        Proposal suggestion = suggested.Value.Proposal!;
        Money amount = Money.Create(level.Value, PlanCalculator.Currency).Value;
        ProposalChange change = ProposalChange.DatedChange(suggestion.Id, line.Id, firstOpenMonth, amount);
        suggestion.StageSuggested(change);
        AddDomainEvent(new ProposalChangeStagedEvent(Id, suggestion.Id, change.Id));

        if (!PlansLevelInPreview(suggestion, line.Id, firstOpenMonth, level.Value, currentMonth))
        {
            _proposals.Remove(suggestion);
            return new SuggestionResult(SuggestionOutcome.NothingToFollow, null);
        }

        return suggested;
    }

    // Whether the suggestion on its own plans the level in its first month, as the preview shows it
    private bool PlansLevelInPreview(Proposal suggestion, LineId lineId, int month, decimal level, DateOnly currentMonth)
    {
        Result<PlanPreview, BudgetError> previewed = Preview([suggestion.Id], currentMonth);
        if (previewed.IsFailure || previewed.Value.Proposals.Any(p => p.Conflict is not null))
        {
            return false;
        }

        PreviewedMonth? previewedMonth = previewed.Value.Lines
            .FirstOrDefault(l => l.Id == lineId && l.ProposalId is null)?
            .Months.FirstOrDefault(m => m.Month == month);

        return previewedMonth is { IsProposed: true } && previewedMonth.Amount.Amount == level;
    }

    // What a line is actually being paid, from its recorded completed months, or null when a follow can't answer the
    // trigger or there is nothing recorded
    internal decimal? RecentLevel(Line line, SuggestionTrigger trigger, Actuals actuals, DateOnly currentMonth)
    {
        if (trigger == SuggestionTrigger.EventMissed || line.LineType == LineType.Event)
        {
            return null;
        }

        int completedMonths = Year.CompareTo(currentMonth.Year) switch
        {
            < 0 => PlanCalculator.MonthsInYear,
            0 => currentMonth.Month - 1,
            _ => 0
        };
        List<decimal> recorded =
        [
            .. Enumerable.Range(1, completedMonths)
                .Select(m => actuals.ForLine(line.Id, m))
                .OfType<decimal>()
        ];
        if (recorded.Count == 0)
        {
            return null;
        }

        decimal level = line.LineType == LineType.Fixed
            ? recorded[^1]
            : recorded.TakeLast(VariableAndProvisionJudge.VariableWindow).Average();

        return Math.Round(level, 2, MidpointRounding.AwayFromZero);
    }
}
