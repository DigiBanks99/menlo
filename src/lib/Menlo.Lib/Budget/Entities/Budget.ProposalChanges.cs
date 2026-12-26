using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The changes staged into a budget's proposals. A staged change has the shape of the plan's change it becomes at
/// commit, is checked against the plan as it is now, and never touches the plan or its planned amounts. A change names
/// a line of the budget, or a new line staged in the same proposal, which exists only inside the proposal.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Stages a baseline amount for a line from a month onwards. Staging the same line and month again replaces the
    /// amount. Unlike committing, an earlier month than the current one is allowed: a commit starts it in the current
    /// month.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal. It can't be an event line.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the amount starts in.</param>
    /// <param name="amount">The amount, not below zero.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal or line, the month isn't a
    /// month of the year, the amount is below zero, the line is an event line, or its amount is calculated from a percentage.</returns>
    public Result<ProposalChange, BudgetError> StageDatedChange(
        ProposalId proposalId,
        LineId lineId,
        int fromMonth,
        Money amount) =>
        StageChecked(proposalId, changes => CheckDatedChange(proposalId, changes, lineId, fromMonth, amount));

    private Result<ProposalChange, BudgetError> CheckDatedChange(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        int fromMonth,
        Money amount)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (amount.Amount < 0)
        {
            return new InvalidProposalChangeError("An amount can't be below zero.");
        }

        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (IsCalculated(changes, lineId))
        {
            return new LineIsCalculatedError(lineId);
        }

        if (target.Value == LineType.Event)
        {
            return new InvalidProposalChangeError("An event line plans its own amounts in chosen months, so it has no baseline to change.");
        }

        return ProposalChange.DatedChange(proposalId, lineId, fromMonth, amount);
    }

    /// <summary>
    /// Stages an event line's amount in one month. Staging the same line and month again replaces the amount, and it takes
    /// the place of a removal staged for that month.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal, which must be an event line.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="amount">The amount the month plans, not below zero.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal or line, the month isn't a
    /// month of the year or is frozen, the amount is below zero, or the line isn't an event line.</returns>
    public Result<ProposalChange, BudgetError> StageEventAmount(
        ProposalId proposalId,
        LineId lineId,
        int month,
        Money amount,
        DateOnly currentMonth) =>
        StageChecked(proposalId, changes => CheckEventAmount(proposalId, changes, lineId, month, amount, currentMonth));

    private Result<ProposalChange, BudgetError> CheckEventAmount(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        int month,
        Money amount,
        DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new EventAmountMonthFrozenError(month);
        }

        if (amount.Amount < 0)
        {
            return new InvalidEventAmountError();
        }

        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (target.Value != LineType.Event)
        {
            return new NotAnEventLineError(lineId);
        }

        return ProposalChange.EventAmount(proposalId, lineId, month, amount);
    }

    /// <summary>
    /// Stages an override of one month of a line, as <see cref="Override"/> would set it at commit: the month plans the
    /// amount given and every other month stays as it is. Staging the same line and month again replaces the amount, and it
    /// takes the place of a removal staged for that month.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal, of any type.</param>
    /// <param name="month">The month, from 1 to 12. It can't be before the current month.</param>
    /// <param name="amount">The amount the month plans instead, not below zero.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal or line, the month isn't a
    /// month of the year or is frozen, or the amount is below zero.</returns>
    public Result<ProposalChange, BudgetError> StageOverride(
        ProposalId proposalId,
        LineId lineId,
        int month,
        Money amount,
        DateOnly currentMonth) =>
        StageChecked(proposalId, changes => CheckOverride(proposalId, changes, lineId, month, amount, currentMonth));

    private Result<ProposalChange, BudgetError> CheckOverride(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        int month,
        Money amount,
        DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        if (BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen)
        {
            return new OverrideMonthFrozenError(month);
        }

        if (amount.Amount < 0)
        {
            return new InvalidOverrideError();
        }

        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        return ProposalChange.Override(proposalId, lineId, month, amount);
    }

    /// <summary>
    /// Stages a conditional change: a line's amount rises (or falls) by a percentage or an amount from the month of a
    /// trigger onwards, and moves when the trigger moves.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal.</param>
    /// <param name="triggerId">The trigger whose month it starts in: one of the budget, or a new one staged in the
    /// proposal.</param>
    /// <param name="percent">The percentage, such as 10 for +10%, not below -100. Give this or
    /// <paramref name="amount"/>, not both.</param>
    /// <param name="amount">The amount in rand the line rises by, or falls by when negative. Give this or
    /// <paramref name="percent"/>, not both.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, line or trigger, or it isn't
    /// exactly one of a percentage or an amount, or the percentage is below -100.</returns>
    public Result<ProposalChange, BudgetError> StageConditionalChange(
        ProposalId proposalId,
        LineId lineId,
        TriggerId triggerId,
        decimal? percent,
        Money? amount) =>
        StageChecked(proposalId, changes => CheckConditionalChange(proposalId, changes, lineId, triggerId, percent, amount));

    private Result<ProposalChange, BudgetError> CheckConditionalChange(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        TriggerId triggerId,
        decimal? percent,
        Money? amount)
    {
        if ((percent is null) == (amount is null))
        {
            return new InvalidConditionalChangeError("A conditional change is a percentage or an amount, not both and not neither.");
        }

        if (percent is < -100m)
        {
            return new InvalidConditionalChangeError("A conditional change can't take a line below zero, so a percentage can't be below -100.");
        }

        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (IsCalculated(changes, lineId))
        {
            return new LineIsCalculatedError(lineId);
        }

        if (!HasTrigger(changes, triggerId))
        {
            return new TriggerNotFoundError(triggerId);
        }

        return ProposalChange.ConditionalChange(proposalId, lineId, triggerId, percent, amount);
    }

    /// <summary>
    /// Stages who pays for a line from a month onwards, as <see cref="SetPayers"/> would change it at commit.
    /// Staging the same line and month again replaces the payers. Unlike committing, an earlier month than the current
    /// one is allowed: a commit starts it in the current month. Planned amounts don't change.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal, whose own payers pay until the month.</param>
    /// <param name="fromMonth">The month, from 1 to 12, the split starts in.</param>
    /// <param name="payers">The new payers, with whole percentage shares from 1 to 100 that add up to 100.</param>
    /// <param name="members">The members, among the payers, who have signed in. The budget can't tell, so the caller
    /// says.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal or line, the month isn't a
    /// month of the year, the payers are wrong, or a payer isn't a member.</returns>
    public Result<ProposalChange, BudgetError> StagePayersChange(
        ProposalId proposalId,
        LineId lineId,
        int fromMonth,
        IReadOnlyList<Payer> payers,
        IReadOnlySet<UserId> members) =>
        StageChecked(proposalId, changes => CheckPayersChange(proposalId, changes, lineId, fromMonth, payers, members));

    private Result<ProposalChange, BudgetError> CheckPayersChange(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        int fromMonth,
        IReadOnlyList<Payer> payers,
        IReadOnlySet<UserId> members)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (PayersProblem(payers) is { } problem)
        {
            return new InvalidPayersError(problem);
        }

        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (payers.FirstOrDefault(payer => !members.Contains(payer.UserId)) is { } stranger)
        {
            return new PayerNotAMemberError(stranger.UserId);
        }

        return ProposalChange.PayersChange(proposalId, lineId, fromMonth, payers);
    }

    /// <summary>
    /// Stages a yearly change for a line: its amount rises (or falls) by a percentage or an amount from a month to
    /// December, and again in every year after. Staging another adds it beside the first, as in the plan.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal.</param>
    /// <param name="fromMonth">The month, from 1 to 12, it starts in. It can't be before the current month. One whose
    /// month has frozen by commit starts in the first open month.</param>
    /// <param name="percent">The percentage, not below -100. Give this or <paramref name="amount"/>, not both.</param>
    /// <param name="amount">The amount, negative for a fall. Give this or <paramref name="percent"/>, not both.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, or the reasons
    /// <see cref="AddYearlyChange"/> gives.</returns>
    public Result<ProposalChange, BudgetError> StageYearlyChange(
        ProposalId proposalId,
        LineId lineId,
        int fromMonth,
        decimal? percent,
        Money? amount,
        DateOnly currentMonth) =>
        StageChecked(proposalId, changes => CheckYearlyChange(proposalId, changes, lineId, fromMonth, percent, amount, currentMonth));

    private Result<ProposalChange, BudgetError> CheckYearlyChange(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        int fromMonth,
        decimal? percent,
        Money? amount,
        DateOnly currentMonth)
    {
        if (YearlyChangeProblem(fromMonth, percent, amount, currentMonth) is { } problem)
        {
            return problem;
        }

        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (IsCalculated(changes, lineId))
        {
            return new LineIsCalculatedError(lineId);
        }

        return ProposalChange.YearlyChange(proposalId, lineId, fromMonth, percent, amount);
    }

    /// <summary>
    /// Stages a seasonal variation for a line: its amount rises (or falls) by a percentage or an amount in the chosen
    /// months only, the same ones every year. Staging another adds it beside the first, as in the plan.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal. It can't be an event line.</param>
    /// <param name="months">The months, each from 1 to 12, at least one of them open and none twice.</param>
    /// <param name="percent">The percentage, not below -100. Give this or <paramref name="amount"/>, not both.</param>
    /// <param name="amount">The amount, negative for a fall. Give this or <paramref name="percent"/>, not both.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, or the reasons
    /// <see cref="AddSeasonalVariation"/> gives.</returns>
    public Result<ProposalChange, BudgetError> StageSeasonalVariation(
        ProposalId proposalId,
        LineId lineId,
        IReadOnlyCollection<int> months,
        decimal? percent,
        Money? amount,
        DateOnly currentMonth) =>
        StageChecked(proposalId, changes => CheckSeasonalVariation(proposalId, changes, lineId, months, percent, amount, currentMonth));

    private Result<ProposalChange, BudgetError> CheckSeasonalVariation(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        IReadOnlyCollection<int> months,
        decimal? percent,
        Money? amount,
        DateOnly currentMonth)
    {
        if (SeasonalVariationProblem(months, percent, amount, currentMonth) is { } problem)
        {
            return problem;
        }

        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (IsCalculated(changes, lineId))
        {
            return new LineIsCalculatedError(lineId);
        }

        if (target.Value == LineType.Event)
        {
            return new InvalidSeasonalVariationError("An event line plans its own amounts in chosen months, so it has no baseline to vary.");
        }

        return ProposalChange.SeasonalVariation(proposalId, lineId, months, percent, amount);
    }

    /// <summary>
    /// Stages the share of an expense line that belongs to a rental unit from a month onwards. Staging the same line,
    /// unit and month again replaces the percentage. Unlike setting it in the plan, an earlier month than the current
    /// one is allowed: a commit starts it in the current month. A share of 0 ends the unit's share.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal.</param>
    /// <param name="rentalUnitId">The rental unit the share belongs to.</param>
    /// <param name="fromMonth">The month, from 1 to 12, it starts in.</param>
    /// <param name="percent">The percentage of the line, from 0 to 100.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="rentalUnits">The rental units, among those the share names, that exist.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, or the reasons
    /// <see cref="SetRentalShare"/> gives, other than a frozen month. The line's rental units are added up with the
    /// proposal's other rental shares and the triggers it moves counted.</returns>
    public Result<ProposalChange, BudgetError> StageRentalShare(
        ProposalId proposalId,
        LineId lineId,
        RentalUnitId rentalUnitId,
        int fromMonth,
        decimal percent,
        DateOnly currentMonth,
        IReadOnlySet<RentalUnitId> rentalUnits) =>
        StageChecked(proposalId, changes => CheckRentalShare(proposalId, changes, lineId, rentalUnitId, fromMonth, percent, currentMonth, rentalUnits));

    private Result<ProposalChange, BudgetError> CheckRentalShare(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        RentalUnitId rentalUnitId,
        int fromMonth,
        decimal percent,
        DateOnly currentMonth,
        IReadOnlySet<RentalUnitId> rentalUnits)
    {
        if (fromMonth is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(fromMonth);
        }

        if (percent is < 0m or > RentalShare.MaxPercent)
        {
            return new InvalidRentalShareError("A rental share is from 0 to 100 percent of the line.");
        }

        LineDirection? direction = _lines.Find(l => l.Id == lineId)?.Direction
            ?? changes.FirstOrDefault(c => c.NewLineId == lineId)?.Direction;
        if (direction is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (direction != LineDirection.Expense)
        {
            return new RentalShareNotExpenseError(lineId);
        }

        if (!rentalUnits.Contains(rentalUnitId))
        {
            return new RentalUnitNotFoundError(rentalUnitId);
        }

        ProposalChange change = ProposalChange.RentalShareChange(proposalId, lineId, rentalUnitId, fromMonth, percent);
        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        IEnumerable<ProposalChange> shares = changes.Where(c => c.LineId == lineId && !c.IsSameAs(change)).Append(change);
        if (!ProposedSharesFit(lineId, shares, firstOpenMonth, Math.Max(fromMonth, firstOpenMonth), TriggerMonthsWith(changes, firstOpenMonth)))
        {
            return new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
        }

        return change;
    }

    /// <summary>
    /// Stages what a line plans as a percentage of a base each month, or that it no longer does. There is one for each
    /// line in a proposal: staging another replaces it. It is checked against the plan with the proposal's own
    /// percentages on top.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="lineId">The line, or a new line staged in the proposal.</param>
    /// <param name="percentage">The percentage, whose base can be a new line staged in the proposal, or
    /// <see langword="null"/> to clear the line's percentage.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, or the reasons
    /// <see cref="SetPercentage"/> gives.</returns>
    public Result<ProposalChange, BudgetError> StagePercentage(ProposalId proposalId, LineId lineId, Percentage? percentage) =>
        StageChecked(proposalId, changes => CheckStagedPercentage(proposalId, changes, lineId, percentage));

    private Result<ProposalChange, BudgetError> CheckStagedPercentage(
        ProposalId proposalId,
        IReadOnlyList<ProposalChange> changes,
        LineId lineId,
        Percentage? percentage)
    {
        Result<LineType, BudgetError> target = TargetLineType(changes, lineId);
        if (target.IsFailure)
        {
            return target.Error;
        }

        if (percentage is not null && StagedPercentageProblem(changes, lineId, percentage) is { } problem)
        {
            return problem;
        }

        return ProposalChange.PercentageChange(proposalId, lineId, percentage);
    }

    /// <summary>
    /// Stages a new line: it exists only inside the proposal until the proposal is committed, so it can't conflict with
    /// anything. Changes staged afterwards name it by the new change's ID. Payslip lines and utility recovery lines
    /// can't be staged: they are added to the plan.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="line">The new line, checked as when a line is added to the plan.</param>
    /// <param name="members">The members, among those the line names, who have signed in.</param>
    /// <param name="beneficiaryTags">The beneficiary tags, among those the line names, that exist.</param>
    /// <returns>The staged change, or why it was refused: the budget has no such proposal, the line is part of a payslip
    /// or tied to a rental unit, or it can't be added to the plan for the reasons <see cref="AddLine"/> gives.</returns>
    public Result<ProposalChange, BudgetError> StageNewLine(
        ProposalId proposalId,
        NewLine line,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags) =>
        StageChecked(proposalId, _ => CheckProposedLine(proposalId, line, members, beneficiaryTags));

    private Result<ProposalChange, BudgetError> CheckProposedLine(
        ProposalId proposalId,
        NewLine line,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags)
    {
        if (line.PayslipId is not null || line.PayslipKind is not null)
        {
            return new InvalidProposalChangeError("A payslip line can't be proposed: add it to the plan.");
        }

        if (line.RentalUnitId is not null)
        {
            return new InvalidProposalChangeError("A utility recovery line can't be proposed: add it to the plan.");
        }

        Result<CheckedNewLine, BudgetError> checkedLine = CheckNewLine(line, members, beneficiaryTags, null);
        if (checkedLine.IsFailure)
        {
            return checkedLine.Error;
        }

        CheckedNewLine ok = checkedLine.Value;

        return ProposalChange.NewLine(
            proposalId, ok.Category.Id, ok.Name, ok.Direction, ok.LineType, line.CanBeCut, ok.Payers, ok.Beneficiary);
    }

    /// <summary>
    /// Takes a change out of a proposal: it leaves the proposal and nothing else. Taking out a new line also takes out
    /// the changes staged to it, which have nothing left to change, and the percentages that follow it. Taking out a new
    /// trigger also takes out the changes that follow it.
    /// </summary>
    /// <param name="proposalId">The proposal.</param>
    /// <param name="proposalChangeId">The change.</param>
    /// <returns>Nothing on success, or why it was refused: the budget has no such proposal, or the proposal has no such
    /// change.</returns>
    public UnitResult<BudgetError> TakeOutProposalChange(ProposalId proposalId, ProposalChangeId proposalChangeId)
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

        if (change.NewLineId is { } newLineId)
        {
            proposal.TakeOutLine(newLineId);
        }
        else if (change.NewTriggerId is { } newTriggerId)
        {
            proposal.TakeOutTrigger(newTriggerId);
        }
        else
        {
            proposal.TakeOut(proposalChangeId);
        }

        AddDomainEvent(new ProposalChangeTakenOutEvent(Id, proposalId, proposalChangeId));

        return UnitResult.Success<BudgetError>();
    }

    // The type of the line a change names: a line of the budget, or a new line among the changes staged with it
    private Result<LineType, BudgetError> TargetLineType(IReadOnlyList<ProposalChange> changes, LineId lineId)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is not null)
        {
            return line.LineType;
        }

        ProposalChange? staged = changes.FirstOrDefault(c => c.NewLineId == lineId);

        return staged is { LineType: { } stagedType }
            ? stagedType
            : new LineNotFoundError(lineId);
    }

    // Stages the change a check makes from the changes already in the proposal, or gives its values to the one that is the
    // same change, which keeps its ID and place
    private Result<ProposalChange, BudgetError> StageChecked(
        ProposalId proposalId,
        Func<IReadOnlyList<ProposalChange>, Result<ProposalChange, BudgetError>> check)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        Result<ProposalChange, BudgetError> change = check(proposal.Changes);
        if (change.IsFailure)
        {
            return change.Error;
        }

        if (proposal.Changes.FirstOrDefault(c => c.IsSameAs(change.Value)) is { } existing)
        {
            return Replace(proposal, existing, change.Value);
        }

        ReplaceRemoval(proposal, change.Value);

        return Stage(proposal, change.Value);
    }

    private ProposalChange Replace(Proposal proposal, ProposalChange change, ProposalChange values)
    {
        change.TakeValuesOf(values);
        proposal.MarkWorkedOn();
        AddDomainEvent(new ProposalChangeStagedEvent(Id, proposal.Id, change.Id));

        return change;
    }

    private ProposalChange Stage(Proposal proposal, ProposalChange change)
    {
        proposal.Stage(change);
        AddDomainEvent(new ProposalChangeStagedEvent(Id, proposal.Id, change.Id));

        return change;
    }
}
