using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Editing the changes staged into a budget's proposals.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Gives a staged change other values. It keeps its ID, kind, line and place, and is checked as if it were staged with
    /// those values into the rest of the proposal. The plan stays as it is.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="proposalChangeId">The change.</param>
    /// <param name="edit">The new values. What is left out stays.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="members">The members, among those the change would name, who have signed in.</param>
    /// <param name="beneficiaryTags">The beneficiary tags, among those the change would name, that exist.</param>
    /// <param name="rentalUnits">The rental units, among those the change would name, that exist.</param>
    /// <returns>The edited change, or why it was refused: the budget has no such proposal or change, the change is a removal,
    /// which has no values, no value of its kind is given, another change in the proposal is the same one, such as for the
    /// same line and month, a new line's type doesn't fit the changes staged to it, or the reasons staging it gives.</returns>
    public Result<ProposalChange, BudgetError> EditProposalChange(
        ProposalId proposalId,
        ProposalChangeId proposalChangeId,
        ProposalChangeEdit edit,
        DateOnly currentMonth,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags,
        IReadOnlySet<RentalUnitId> rentalUnits)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        ProposalChange? change = proposal.Changes.FirstOrDefault(c => c.Id == proposalChangeId);
        if (change is null)
        {
            return new ProposalChangeNotFoundError(proposalChangeId);
        }

        if (edit.ProblemFor(change.Kind) is { } problem)
        {
            return new InvalidProposalChangeError(problem);
        }

        // Staging a change of a trigger already gives the one there its new name and month
        if ((change.NewTriggerId ?? (change.Kind == ProposalChangeKind.TriggerChange ? change.TriggerId : null)) is { } triggerId)
        {
            Result<ProposalChange, BudgetError> trigger = StageTriggerChange(
                proposalId,
                triggerId,
                edit.Name ?? change.TriggerName,
                edit.Month ?? change.Month,
                currentMonth);
            if (trigger.IsSuccess)
            {
                proposal.MarkWorkedOn();
            }

            return trigger;
        }

        IReadOnlyList<ProposalChange> others = [.. proposal.Changes.Where(c => c != change)];
        Result<ProposalChange, BudgetError> edited = CheckEdit(change, others, edit, currentMonth, members, beneficiaryTags, rentalUnits);
        if (edited.IsFailure)
        {
            return edited.Error;
        }

        if (others.Any(other => other.IsSameAs(edited.Value)))
        {
            return new InvalidProposalChangeError("The proposal already has this change, for the same line and month. Edit that one, or take it out first.");
        }

        ReplaceRemoval(proposal, edited.Value);

        return Replace(proposal, change, edited.Value);
    }

    // The change as it would be staged with its new values beside the proposal's other changes, or why it can't be
    private Result<ProposalChange, BudgetError> CheckEdit(
        ProposalChange change,
        IReadOnlyList<ProposalChange> others,
        ProposalChangeEdit edit,
        DateOnly currentMonth,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags,
        IReadOnlySet<RentalUnitId> rentalUnits)
    {
        ProposalId id = change.ProposalId;
        int month = edit.Month ?? change.Month ?? 0;
        IReadOnlyList<Payer> payers = edit.Payers ?? change.Payers;

        // A rise is a percentage or an amount, so giving one takes the place of the other
        bool keepsRise = edit.Percent is null && edit.Amount is null;
        decimal? percent = keepsRise ? change.Percent : edit.Percent;
        Money? amount = keepsRise ? change.Amount : edit.Amount;

        if (change.Kind == ProposalChangeKind.NewLine)
        {
            NewLine line = new(
                change.CategoryId!.Value,
                edit.Name ?? change.LineName,
                change.Direction,
                edit.LineType ?? change.LineType,
                payers,
                edit.Beneficiary ?? change.Beneficiary,
                change.CanBeCut);

            return LineTypeProblem(change.NewLineId!.Value, line.LineType, others) is { } unfit
                ? unfit
                : CheckProposedLine(id, line, members, beneficiaryTags);
        }

        LineId lineId = change.LineId!.Value;

        return change.Kind switch
        {
            ProposalChangeKind.DatedChange => CheckDatedChange(id, others, lineId, month, amount!.Value),
            ProposalChangeKind.EventAmount => CheckEventAmount(id, others, lineId, month, amount!.Value, currentMonth),
            ProposalChangeKind.Override => CheckOverride(id, others, lineId, month, amount!.Value, currentMonth),
            ProposalChangeKind.YearlyChange => CheckYearlyChange(id, others, lineId, month, percent, amount, currentMonth),
            ProposalChangeKind.SeasonalVariation =>
                CheckSeasonalVariation(id, others, lineId, edit.Months ?? change.Months!, percent, amount, currentMonth),
            ProposalChangeKind.ConditionalChange =>
                CheckConditionalChange(id, others, lineId, edit.TriggerId ?? change.TriggerId!.Value, percent, amount),
            ProposalChangeKind.PayersChange => CheckPayersChange(id, others, lineId, month, payers, members),
            ProposalChangeKind.TriggeredPayers =>
                CheckTriggeredPayers(id, others, lineId, edit.TriggerId ?? change.TriggerId!.Value, payers, members),
            ProposalChangeKind.RentalShareChange => CheckRentalShare(
                id, others, lineId, edit.RentalUnitId ?? change.RentalUnitId!.Value, month, percent!.Value, currentMonth, rentalUnits),
            ProposalChangeKind.TriggeredRentalShare => CheckTriggeredRentalShare(
                id,
                others,
                lineId,
                edit.TriggerId ?? change.TriggerId!.Value,
                edit.RentalUnitId ?? change.RentalUnitId!.Value,
                percent!.Value,
                currentMonth,
                rentalUnits),
            _ => CheckStagedPercentage(id, others, lineId, edit.Percentage!.Value.Value)
        };
    }

    // Why a new line can't become a type with the changes the proposal stages to it; nothing when it can
    private static BudgetError? LineTypeProblem(LineId newLineId, LineType? lineType, IReadOnlyList<ProposalChange> others)
    {
        ProposalChange[] staged = [.. others.Where(c => c.LineId == newLineId)];
        if (lineType != LineType.Event)
        {
            return staged.Any(c => c.Kind == ProposalChangeKind.EventAmount)
                ? new InvalidProposalChangeError("The proposal gives the line an amount in one month, which only an event line has. Take that change out first.")
                : null;
        }

        if (staged.Any(c => c.Percentage is not null))
        {
            return new EventLineCannotFollowError(newLineId);
        }

        return staged.Any(c => c.Kind is ProposalChangeKind.DatedChange or ProposalChangeKind.SeasonalVariation)
            ? new InvalidProposalChangeError("The proposal changes the line's monthly amount, which an event line doesn't have. Take that change out first.")
            : null;
    }
}
