using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The agent's suggestions: proposals it wrote, with the reason, and what the budget remembers of the ones a member
/// dismissed.
/// </summary>
public sealed partial class Budget
{
    private readonly List<DismissedSuggestion> _dismissedSuggestions = [];

    /// <summary>
    /// Gets what the budget remembers of dismissed suggestions.
    /// </summary>
    public IReadOnlyCollection<DismissedSuggestion> DismissedSuggestions => _dismissedSuggestions.AsReadOnly();

    /// <summary>
    /// Offers a suggestion for a line, as the agent. A line has one open suggestion for each trigger: the agent
    /// replaces its own when the figures moved, but never one a member has worked on, and it doesn't make a suggestion
    /// again that a member dismissed until the line is doing worse than it was then or, for a suggestion a net triggered,
    /// that net's lowest planned figure is lower than it was then. Only an expense line can be
    /// suggested for. It is never an income line, a payslip line or a line that takes a rental share, which the agent
    /// never changes.
    /// </summary>
    /// <param name="lineId">The line the suggestion is about.</param>
    /// <param name="trigger">What the agent noticed.</param>
    /// <param name="band">How the line is doing now.</param>
    /// <param name="name">The suggestion's name, as a proposal's.</param>
    /// <param name="reason">What it noticed and the figures behind it, at most <see cref="Proposal.MaxReasonLength"/>
    /// characters.</param>
    /// <param name="net">The net that triggered the suggestion and its lowest planned figure now, or
    /// <see langword="null"/> when no net did.</param>
    /// <returns>What came of it, or why it is refused: the budget has no such line, the line is one the agent never
    /// changes, or the name or reason is blank or too long.</returns>
    public Result<SuggestionResult, BudgetError> Suggest(
        LineId lineId,
        SuggestionTrigger trigger,
        VarianceBand band,
        string? name,
        string? reason,
        NetFigure? net = null)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (line.Direction != LineDirection.Expense || line.PayslipId is not null || line.RentalShares.Count > 0)
        {
            return new SuggestionNotAllowedError(lineId);
        }

        string? trimmedName = name?.Trim();
        if (string.IsNullOrEmpty(trimmedName) || trimmedName.Length > Proposal.MaxNameLength)
        {
            return new InvalidProposalNameError(name);
        }

        string? trimmedReason = reason?.Trim();
        if (string.IsNullOrEmpty(trimmedReason) || trimmedReason.Length > Proposal.MaxReasonLength)
        {
            return new InvalidSuggestionReasonError(reason);
        }

        DismissedSuggestion? dismissed = _dismissedSuggestions.Find(d => d.LineId == lineId && d.Trigger == trigger);
        if (dismissed is not null && !dismissed.AllowsSuggestingAt(band, net))
        {
            return new SuggestionResult(SuggestionOutcome.Remembered, null);
        }

        Proposal? open = _proposals.Find(p => p.SuggestedLineId == lineId && p.Trigger == trigger);
        if (open is not null)
        {
            if (open.WorkedOn)
            {
                return new SuggestionResult(SuggestionOutcome.LeftAlone, open);
            }

            if (open.Says(trimmedName, band, trimmedReason, net))
            {
                return new SuggestionResult(SuggestionOutcome.Unchanged, open);
            }

            open.Restate(trimmedName, band, trimmedReason, net);
            return new SuggestionResult(SuggestionOutcome.Replaced, open);
        }

        Proposal suggestion = Proposal.CreateSuggestion(Id, trimmedName, lineId, trigger, band, trimmedReason, net);
        _proposals.Add(suggestion);
        AddDomainEvent(new ProposalCreatedEvent(Id, suggestion.Id));

        return new SuggestionResult(SuggestionOutcome.Created, suggestion);
    }

    // A dismissed suggestion is remembered by line and trigger, with how the line was doing when it was dismissed and, for a net's suggestion, the net's lowest planned figure
    private void RememberDismissed(Proposal suggestion)
    {
        LineId lineId = suggestion.SuggestedLineId!.Value;
        SuggestionTrigger trigger = suggestion.Trigger!.Value;
        VarianceBand band = suggestion.Band ?? VarianceBand.NotKnown;

        DismissedSuggestion? remembered = _dismissedSuggestions.Find(d => d.LineId == lineId && d.Trigger == trigger);
        if (remembered is null)
        {
            _dismissedSuggestions.Add(DismissedSuggestion.Remember(Id, lineId, trigger, band, suggestion.Net));
        }
        else
        {
            remembered.Update(band, suggestion.Net);
        }
    }

    // What the agent said about a line that has gone has nothing left to say, and nothing is left to remember
    private void ForgetSuggestionsAbout(LineId lineId)
    {
        _proposals.RemoveAll(p => p.SuggestedLineId == lineId);
        _dismissedSuggestions.RemoveAll(d => d.LineId == lineId);
    }
}
