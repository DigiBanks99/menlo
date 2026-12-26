using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using System.Text.Json.Serialization;

namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets/{year}/proposals</c>: a new, empty proposal.
/// </summary>
/// <param name="Name">The proposal's name, at most 90 characters.</param>
public sealed record CreateProposalRequest(string? Name);

/// <summary>
/// The body of <c>PATCH /api/budgets/{year}/proposals/{id}</c>.
/// </summary>
/// <param name="Name">The new name, at most 90 characters.</param>
public sealed record RenameProposalRequest(string? Name);

/// <summary>
/// A proposal.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Changes">The changes staged into it, in the order they were staged. Empty when it has none.</param>
/// <param name="Suggestion">What the agent noticed and why, when the agent wrote the proposal: its marker. Absent for a
/// proposal a member made.</param>
public sealed record ProposalDto(
    Guid Id,
    string Name,
    IReadOnlyList<ProposalChangeDto>? Changes = null,
    SuggestionDto? Suggestion = null);

/// <summary>
/// The agent's marker on a proposal it wrote, with its trigger and reason.
/// </summary>
/// <param name="Trigger">What the agent noticed: <c>variableOverTrend</c>, <c>variableUnderTrend</c>,
/// <c>provisionOver</c>, <c>fixedAmountChanged</c> or <c>eventMissed</c>.</param>
/// <param name="LineId">The line the suggestion is about.</param>
/// <param name="Band">How the line was doing when the agent made the suggestion.</param>
/// <param name="Reason">Why it was made: what it noticed and the figures behind it.</param>
/// <param name="WorkedOn">Whether a member has worked on it, in which case the agent leaves it alone.</param>
public sealed record SuggestionDto(
    SuggestionTrigger Trigger,
    Guid LineId,
    VarianceBand Band,
    string Reason,
    bool WorkedOn);

/// <summary>
/// What the agent offers for a line: handed to <c>BudgetProposalHandlers.SuggestAsync</c>, which a run calls. It has no
/// endpoint of its own.
/// </summary>
/// <param name="LineId">The line the suggestion is about.</param>
/// <param name="Trigger">What the agent noticed.</param>
/// <param name="Band">How the line is doing now.</param>
/// <param name="Name">The suggestion's name, as a proposal's.</param>
/// <param name="Reason">Why it is made, at most 500 characters.</param>
public sealed record SuggestRequest(Guid LineId, SuggestionTrigger Trigger, VarianceBand Band, string? Name, string? Reason);

/// <summary>
/// What came of offering a suggestion.
/// </summary>
/// <param name="Outcome">Whether it was made, replaced, already there, left alone or remembered as dismissed.</param>
/// <param name="Proposal">The suggestion, or <see langword="null"/> when it was remembered as dismissed.</param>
public sealed record SuggestionResultDto(SuggestionOutcome Outcome, ProposalDto? Proposal);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/proposals/{id}/changes</c>: one change to stage into the proposal. What is
/// needed depends on <paramref name="Kind"/>, and the shapes are the plan's own change endpoints'.
/// </summary>
/// <param name="Kind">What kind of change: <c>datedChange</c> (a line's amount from a month onwards),
/// <c>eventAmount</c> (an event line's amount in one month), <c>override</c> (a line's amount in one month only),
/// <c>yearlyChange</c> (a rise or fall from a month onwards, every year), <c>seasonalVariation</c> (a rise or fall in the
/// same months every year),
/// <c>conditionalChange</c> (from a trigger's month onwards),
/// <c>payersChange</c> (who pays for a line from a month onwards), <c>rentalShareChange</c> (a rental unit's share of an
/// expense line from a month onwards), <c>percentageChange</c> (what a line plans as a percentage of another line, or that
/// it no longer does), <c>newLine</c>, <c>newTrigger</c> (something expected to happen in a month), <c>triggerChange</c>
/// (another month or name for a trigger), <c>removal</c> (a line no longer has a change the plan holds),
/// <c>triggeredPayers</c> (who pays for a line from a trigger's month onwards) or <c>triggeredRentalShare</c> (a rental
/// unit's share of an expense line from a trigger's month onwards).</param>
/// <param name="LineId">The line the change is to: a line of the budget, or the ID of a new line staged in this
/// proposal. Not for a <c>newLine</c>, a <c>newTrigger</c> or a <c>triggerChange</c>.</param>
/// <param name="Month">The month, from 1 to 12, a <c>datedChange</c>, <c>yearlyChange</c>, <c>payersChange</c> or <c>rentalShareChange</c> starts in or an
/// <c>eventAmount</c> or <c>override</c> is planned in. A dated change, who-pays change or rental share may start before the current month: a commit starts it in the current month.
/// For a <c>newTrigger</c> or a <c>triggerChange</c> it is the month the trigger is expected in, which can't be before the current month.</param>
/// <param name="Amount">The amount in rand: a dated change's, an event amount's or an override's, not below zero, or the rise of a
/// yearly change, a seasonal variation or a conditional change, negative for a fall. Those three give this or
/// <paramref name="Percent"/>.</param>
/// <param name="Percent">The percentage of a yearly change, a seasonal variation or a conditional change, such as 10 for
/// +10%, not below -100, or a rental share's, from 0 to 100.</param>
/// <param name="TriggerId">The trigger a <c>conditionalChange</c>, <c>triggeredPayers</c> or <c>triggeredRentalShare</c> follows or a <c>triggerChange</c> is to: a trigger of the
/// budget, or the <c>triggerId</c> of a new trigger staged in this proposal.</param>
/// <param name="Line">The new line, for a <c>newLine</c>, as when a line is added to the plan. A payslip line or utility
/// recovery line can't be proposed.</param>
/// <param name="Payers">The new payers of a <c>payersChange</c> or <c>triggeredPayers</c>, with whole percentage shares from 1 to 100 that add up
/// to 100.</param>
/// <param name="Months">The months, each from 1 to 12, a <c>seasonalVariation</c> shapes, at least one of them open.</param>
/// <param name="RentalUnitId">The rental unit a <c>rentalShareChange</c> or <c>triggeredRentalShare</c> gives the share to.</param>
/// <param name="Percentage">What a <c>percentageChange</c> sets: <c>{ rate, baseLineId }</c> to follow a line of the budget or
/// a new line staged in this proposal, <c>{ rate, basePayslipId }</c> to follow a payslip's gross pay, or <c>null</c> to
/// clear the line's percentage.</param>
/// <param name="Name">The name of a <c>newTrigger</c>, at most 90 characters, or the new name of a <c>triggerChange</c>,
/// which gives this, <paramref name="Month"/> or both.</param>
/// <param name="Removes">The plan's change a <c>removal</c> takes off the line.</param>
public sealed record StageProposalChangeRequest(
    ProposalChangeKind? Kind,
    Guid? LineId = null,
    int? Month = null,
    decimal? Amount = null,
    decimal? Percent = null,
    Guid? TriggerId = null,
    AddLineRequest? Line = null,
    IReadOnlyList<PayerDto>? Payers = null,
    IReadOnlyList<int>? Months = null,
    Guid? RentalUnitId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PercentageValue? Percentage = null,
    string? Name = null,
    RemovedChangeDto? Removes = null);

/// <summary>
/// The body of <c>PATCH /api/budgets/{year}/proposals/{id}/changes/{changeId}</c>: other values for a staged change, in
/// the fields its kind is staged with. What is left out stays. A removal has no values to edit.
/// </summary>
/// <param name="Month">The month, from 1 to 12, the change is in or starts in, or a trigger is expected in.</param>
/// <param name="Amount">The amount in rand. Where a change rises by a percentage or an amount, it takes the place of the
/// percentage.</param>
/// <param name="Percent">The percentage a change rises by, which takes the place of an amount, or a rental share's.</param>
/// <param name="TriggerId">The trigger the change follows.</param>
/// <param name="Line">The new values of a new line, for a <c>newLine</c>, which has no others.</param>
/// <param name="Payers">Who pays, for a <c>payersChange</c> or <c>triggeredPayers</c>.</param>
/// <param name="Months">The months of a <c>seasonalVariation</c>.</param>
/// <param name="RentalUnitId">The rental unit of a <c>rentalShareChange</c> or <c>triggeredRentalShare</c>.</param>
/// <param name="Percentage">What a <c>percentageChange</c> sets, or <c>null</c> to clear the line's percentage.</param>
/// <param name="Name">The name of a <c>newTrigger</c> or <c>triggerChange</c>.</param>
public sealed record EditProposalChangeRequest(
    int? Month = null,
    decimal? Amount = null,
    decimal? Percent = null,
    Guid? TriggerId = null,
    EditProposedLineRequest? Line = null,
    IReadOnlyList<PayerDto>? Payers = null,
    IReadOnlyList<int>? Months = null,
    Guid? RentalUnitId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PercentageValue? Percentage = null,
    string? Name = null);

/// <summary>
/// Other values for a new line staged into a proposal. What is left out stays.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="LineType">How it is judged.</param>
/// <param name="Payers">Who pays for it, with whole percentage shares that add up to 100.</param>
/// <param name="Beneficiary">Who it is for.</param>
public sealed record EditProposedLineRequest(
    string? Name = null,
    LineType? LineType = null,
    IReadOnlyList<PayerDto>? Payers = null,
    BeneficiaryDto? Beneficiary = null);

/// <summary>
/// A change staged into a proposal. The plan is not changed by it.
/// </summary>
/// <param name="Id">The change's ID, which takes it out again.</param>
/// <param name="Kind">What kind of change it is.</param>
/// <param name="LineId">The line it is to. For a new line this is the new line's own ID, which later changes name.</param>
/// <param name="Month">The month a dated change, a yearly change, a who-pays change or a rental share starts in, or an event amount or an override is planned in,
/// or the month a new or changed trigger is expected in.</param>
/// <param name="Amount">The amount in rand, or the amount a yearly change, a seasonal variation or a conditional change
/// rises by.</param>
/// <param name="Percent">The percentage of a yearly change, a seasonal variation or a conditional change, or a rental share.</param>
/// <param name="TriggerId">The trigger a conditional change, a triggered who-pays change or a triggered rental share follows or a trigger change is to. For a new trigger this is
/// the new trigger's own ID, which later changes name.</param>
/// <param name="Line">The new line, for a new line.</param>
/// <param name="Payers">The new payers, for a who-pays change, dated or triggered.</param>
/// <param name="Months">The months a seasonal variation shapes, earliest first, or <see langword="null"/> for the other kinds.</param>
/// <param name="RentalUnitId">The rental unit a rental share belongs to, or <see langword="null"/> for the other kinds.</param>
/// <param name="Percentage">What a percentage change sets, or <see langword="null"/> when it clears the line's percentage and
/// for the other kinds.</param>
/// <param name="Name">The name of a new trigger, or the new name a trigger change gives; <see langword="null"/> when it keeps
/// its name and for the other kinds.</param>
/// <param name="Removes">The plan's change a removal takes off the line, or <see langword="null"/> for the other kinds.</param>
public sealed record ProposalChangeDto(
    Guid Id,
    ProposalChangeKind Kind,
    Guid? LineId,
    int? Month,
    decimal? Amount,
    decimal? Percent,
    Guid? TriggerId,
    ProposedLineDto? Line,
    IReadOnlyList<PayerDto>? Payers = null,
    IReadOnlyList<int>? Months = null,
    Guid? RentalUnitId = null,
    PercentageDto? Percentage = null,
    string? Name = null,
    RemovedChangeDto? Removes = null);

/// <summary>
/// The plan's change a removal takes off its line.
/// </summary>
/// <param name="Kind">What kind of change it is: <c>override</c>, <c>eventAmount</c>, <c>yearlyChange</c>,
/// <c>seasonalVariation</c> or <c>conditionalChange</c>.</param>
/// <param name="Month">The month, from 1 to 12, of an override or an event amount. Not for the other kinds.</param>
/// <param name="Id">The ID of a yearly change, a seasonal variation or a conditional change. Not for the other
/// kinds.</param>
public sealed record RemovedChangeDto(
    ProposalChangeKind? Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Month = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Id = null);

/// <summary>
/// A new line staged into a proposal, which exists only inside it until it is committed.
/// </summary>
/// <param name="CategoryId">The category it sits in.</param>
/// <param name="Name">Its name.</param>
/// <param name="Direction">Whether it is income or an expense.</param>
/// <param name="LineType">How it is judged.</param>
/// <param name="Payers">Who pays for it, with their shares.</param>
/// <param name="Beneficiary">Who it is for.</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting it.</param>
public sealed record ProposedLineDto(
    Guid CategoryId,
    string Name,
    LineDirection Direction,
    LineType LineType,
    IReadOnlyList<PayerDto> Payers,
    BeneficiaryDto Beneficiary,
    bool CanBeCut);
