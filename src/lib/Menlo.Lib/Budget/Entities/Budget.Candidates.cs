using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The agent's model suggestions: a candidate the check accepted, written as a suggestion that holds all of its changes.
/// </summary>
public sealed partial class Budget
{
    private const int MaxSuggestionNameLength = Proposal.MaxNameLength;

    /// <summary>
    /// Writes a candidate the check accepted as a suggestion: a proposal with the candidate's dated changes and, for a
    /// candidate that changes who pays, its payers from the month it starts, staged without counting as a member's work
    /// on it. It is offered through <see cref="Suggest"/>, so a line has one open suggestion for each kind of candidate,
    /// the agent replaces its own (and everything staged in it) when the figures move, never one a member has worked on,
    /// and never one a member dismissed until the line is doing worse or the net's lowest planned figure is lower. The changes are then checked through the preview:
    /// the suggestion alone must show its first change taking effect, or it isn't kept.
    /// </summary>
    /// <param name="candidate">The candidate the check accepted. Its reason becomes the suggestion's reason.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>What came of it, or why it is refused, as <see cref="Suggest"/> refuses. A suggestion the preview doesn't
    /// show taking effect comes back as <see cref="SuggestionOutcome.NothingToFollow"/>.</returns>
    public Result<SuggestionResult, BudgetError> SuggestCandidate(CheckedCandidate candidate, DateOnly currentMonth)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        LineId lineId = candidate.Line.LineId;
        Result<SuggestionResult, BudgetError> suggested = Suggest(
            lineId,
            TriggerOf(candidate.Kind),
            candidate.Line.BandBefore,
            NameOf(candidate),
            candidate.Reason,
            NetOf(candidate, lineId, currentMonth));
        if (suggested.IsFailure || suggested.Value.Outcome is not (SuggestionOutcome.Created or SuggestionOutcome.Replaced))
        {
            return suggested;
        }

        Proposal suggestion = suggested.Value.Proposal!;
        foreach (CandidateStep step in candidate.Steps)
        {
            StageSuggestion(suggestion, ProposalChange.DatedChange(suggestion.Id, lineId, step.Month, step.Amount));
        }

        if (candidate.PayersAfter is { Count: > 0 } payers)
        {
            StageSuggestion(
                suggestion,
                ProposalChange.PayersChange(suggestion.Id, lineId, candidate.Line.MonthStart, payers.Select(p => new Payer(p.MemberId, p.Percent))));
        }

        if (!TakesEffectInPreview(suggestion, candidate, currentMonth))
        {
            _proposals.Remove(suggestion);
            return new SuggestionResult(SuggestionOutcome.NothingToFollow, null);
        }

        return suggested;
    }

    // The net the candidate is for: the one a dismissed suggestion for this line and kind remembers, so the figures are
    // compared like for like, or else the net with the lowest planned figure in the open months. Null when the year has
    // no open month
    private NetFigure? NetOf(CheckedCandidate candidate, LineId lineId, DateOnly currentMonth)
    {
        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        if (firstOpenMonth > PlanCalculator.MonthsInYear)
        {
            return null;
        }

        List<NetFigure> figures =
        [
            .. candidate.Nets.Select(n => new NetFigure(
                n.MemberId,
                Money.Create(n.Planned.Skip(firstOpenMonth - 1).DefaultIfEmpty(0m).Min(), PlanCalculator.Currency).Value))
        ];
        DismissedSuggestion? dismissed = _dismissedSuggestions.Find(d => d.LineId == lineId && d.Trigger == TriggerOf(candidate.Kind));
        if (dismissed?.Net is { } remembered)
        {
            // A net the check no longer lists leaves the memory on its band alone
            int index = figures.FindIndex(f => f.IsSameNetAs(remembered));
            return index < 0 ? null : figures[index];
        }

        return figures.Count == 0 ? null : figures.MinBy(f => f.LowestPlanned.Amount);
    }

    private void StageSuggestion(Proposal suggestion, ProposalChange change)
    {
        suggestion.StageSuggested(change);
        AddDomainEvent(new ProposalChangeStagedEvent(Id, suggestion.Id, change.Id));
    }

    // Whether the suggestion on its own shows in the preview without a conflict, with its first amount planned in its
    // first month when it changes amounts
    private bool TakesEffectInPreview(Proposal suggestion, CheckedCandidate candidate, DateOnly currentMonth)
    {
        Result<PlanPreview, BudgetError> previewed = Preview([suggestion.Id], currentMonth);
        if (previewed.IsFailure || previewed.Value.Proposals.Any(p => p.Conflict is not null))
        {
            return false;
        }

        if (candidate.Steps.Count == 0)
        {
            return true;
        }

        CandidateStep first = candidate.Steps[0];
        PreviewedMonth? month = previewed.Value.Lines
            .FirstOrDefault(l => l.Id == candidate.Line.LineId && l.ProposalId is null)?
            .Months.FirstOrDefault(m => m.Month == first.Month);

        return month is { IsProposed: true } && month.Amount.Amount == first.Amount.Amount;
    }

    /// <summary>
    /// The trigger a candidate of a kind is suggested under.
    /// </summary>
    /// <param name="kind">The candidate's kind.</param>
    /// <returns>The trigger.</returns>
    public static SuggestionTrigger TriggerOf(CandidateKind kind) => kind switch
    {
        CandidateKind.Follow => SuggestionTrigger.NetFollow,
        CandidateKind.Cut => SuggestionTrigger.NetCut,
        CandidateKind.Pause => SuggestionTrigger.NetPause,
        CandidateKind.WhoPays => SuggestionTrigger.NetWhoPays,
        _ => SuggestionTrigger.NetMoveMoney
    };

    private static string NameOf(CandidateKind kind, string line, int month, decimal amount, int? resumeMonth)
    {
        string from = MonthName(month);
        return kind switch
        {
            CandidateKind.Follow => $"Follow {line} at {FixedAndEventJudge.FormatRand(amount)}",
            CandidateKind.Cut => $"Cut {line} to {FixedAndEventJudge.FormatRand(amount)} from {from}",
            CandidateKind.Pause => $"Pause {line} from {from} until {MonthName(resumeMonth ?? month)}",
            CandidateKind.WhoPays => $"Change who pays {line} from {from}",
            _ => $"Move part of {line} between members from {from}"
        };
    }

    private static string NameOf(CheckedCandidate candidate)
    {
        string name = NameOf(
            candidate.Kind,
            candidate.Line.LineName,
            candidate.Line.MonthStart,
            candidate.Line.PlannedAfter,
            candidate.Steps.Count > 1 ? candidate.Steps[1].Month : null);

        return name.Length <= MaxSuggestionNameLength ? name : name[..(MaxSuggestionNameLength - 1)] + "…";
    }

    private static string MonthName(int month) =>
        CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);
}
