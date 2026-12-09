using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets/{year}/commits</c>: amounts committed to lines from a month onwards.
/// </summary>
/// <param name="FromMonth">The month, from 1 to 12, the amounts start in. It can't be before the current month.</param>
/// <param name="Changes">The amount for each line from <paramref name="FromMonth"/> onwards. A line can be in it once.</param>
public sealed record CommitRequest(int FromMonth, IReadOnlyList<LineAmountDto>? Changes);

/// <summary>
/// A line's monthly amount in a commit.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Amount">Its amount in rand from the commit's month onwards, not below zero. Zero ends the line.</param>
public sealed record LineAmountDto(Guid LineId, decimal Amount);

/// <summary>
/// What a commit wrote: the recalculated months of each line it committed.
/// </summary>
/// <param name="FromMonth">The month the amounts start in.</param>
/// <param name="Lines">The lines committed, with the months that were recalculated.</param>
public sealed record CommitDto(int FromMonth, IReadOnlyList<CommittedLineDto> Lines);

/// <summary>
/// The months recalculated for a committed line.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Months">Each month from the current month to December, with what it now plans.</param>
public sealed record CommittedLineDto(Guid LineId, IReadOnlyList<PlannedMonthDto> Months);

/// <summary>
/// What a line plans for a month.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Amount">The planned amount in rand.</param>
public sealed record PlannedMonthDto(int Month, decimal Amount);

/// <summary>
/// A year's plan: its categories with their lines and what each line plans for each month. With proposals switched on
/// it is a preview, worked out in memory and never stored.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Categories">Every category, each top-level one followed by its subcategories, by name.</param>
/// <param name="Proposals">The proposals switched on, in the order they were switched on, each applied or blocked;
/// <see langword="null"/> when none is switched on.</param>
public sealed record PlanDto(
    int Year,
    IReadOnlyList<PlanCategoryDto> Categories,
    IReadOnlyList<PreviewProposalDto>? Proposals = null);

/// <summary>
/// A year's whole budget as the connector reads it: the plan's categories and lines, the triggers, and a version.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Categories">Every category, each top-level one followed by its subcategories, by name.</param>
/// <param name="Triggers">The year's triggers, earliest month first.</param>
/// <param name="Version">An opaque string that changes whenever the budget is changed, read in the same load as the
/// rest.</param>
public sealed record BudgetReadDto(
    int Year,
    IReadOnlyList<PlanCategoryDto> Categories,
    IReadOnlyList<TriggerDto> Triggers,
    string Version);

/// <summary>
/// A proposal switched on in a preview.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Blocked">Whether it is blocked by a conflict, so its changes aren't in the preview.</param>
/// <param name="Conflict">What blocks it, or <see langword="null"/> when it is applied.</param>
public sealed record PreviewProposalDto(Guid Id, string Name, bool Blocked, ProposalConflictDto? Conflict);

/// <summary>
/// Why a proposal is blocked: a proposal switched on before it changes the same line in at least one of the same
/// months.
/// </summary>
/// <param name="ProposalId">The proposal it clashes with.</param>
/// <param name="ProposalName">That proposal's name.</param>
/// <param name="LineId">The line both change.</param>
/// <param name="LineName">The line's name.</param>
/// <param name="Months">The months, from 1 to 12, both change it in, earliest first.</param>
public sealed record ProposalConflictDto(
    Guid ProposalId,
    string ProposalName,
    Guid LineId,
    string LineName,
    IReadOnlyList<int> Months);

/// <summary>
/// A category in the plan.
/// </summary>
/// <param name="Id">The category's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ParentId">The top-level category it sits under, or <see langword="null"/> when it is top-level.</param>
/// <param name="IsSetUp">Whether its form has been saved at least once.</param>
/// <param name="Lines">The lines in it, by name. Only a lowest-level category has any.</param>
/// <param name="Unsorted">For each of the twelve months, January first, the sum of the category's unsorted payment
/// splits (a refund counts against it), or <see langword="null"/> for a month with none. <see langword="null"/>
/// altogether for a category with no unsorted split in the year.</param>
public sealed record PlanCategoryDto(
    Guid Id,
    string Name,
    Guid? ParentId,
    bool IsSetUp,
    IReadOnlyList<PlanLineDto> Lines,
    IReadOnlyList<decimal?>? Unsorted = null);

/// <summary>
/// A line in the plan.
/// </summary>
/// <param name="Id">The line's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Direction">Whether it is income or an expense.</param>
/// <param name="Months">What it plans for each of the twelve months, January first. A month nothing has planned is 0.</param>
/// <param name="Total">The year's total, the twelve months added.</param>
/// <param name="YearlyChanges">The yearly changes on the line, earliest month first.</param>
/// <param name="ConditionalChanges">The conditional changes on the line, earliest trigger month first.</param>
/// <param name="SeasonalVariations">The seasonal variations on the line, earliest month first.</param>
/// <param name="MonthLayers">For each of the twelve months, January first, the layers that shaped its amount and, when
/// it is overridden, the calculated amount beneath the override.</param>
/// <param name="LineType">Whether the line is fixed, variable, a provision or an event line. Event lines have amounts
/// in chosen months instead of a baseline.</param>
/// <param name="StoredMonths">In a preview, for a line a switched-on proposal changes, what each of the twelve months
/// plans now, January first, to strike through; otherwise <see langword="null"/>.</param>
/// <param name="ProposalId">In a preview, the proposal a new line is staged in; <see langword="null"/> for a line of
/// the plan.</param>
/// <param name="Actuals">For each of the twelve months, January first, the sum of the payment splits on the line (a
/// refund counts against it); where none is recorded, the planned amount standing in. A recorded R0 is 0.
/// <see langword="null"/> for a month where an unsorted split on the line's category turns the stand-in off, and
/// <see langword="null"/> altogether for a line a proposal stages.</param>
/// <param name="StandIns">For each of the twelve months, whether <paramref name="Actuals"/> is the plan standing in.
/// <see langword="null"/> altogether for a line a proposal stages.</param>
/// <param name="Bands">For each of the twelve months, January first, the band the line's actual is in against its
/// plan. A month with nothing recorded, a stand-in, or one still ahead is <c>NotKnown</c>, and the current month
/// shows only what is certain. <see langword="null"/> altogether for a line a proposal stages.</param>
/// <param name="Payers">In a preview, for a line a switched-on proposal changes who pays for, who pays in each of the
/// twelve months, January first; otherwise <see langword="null"/>.</param>
public sealed record PlanLineDto(
    Guid Id,
    string Name,
    LineDirection Direction,
    IReadOnlyList<decimal> Months,
    decimal Total,
    IReadOnlyList<YearlyChangeDto>? YearlyChanges = null,
    IReadOnlyList<ConditionalChangeDto>? ConditionalChanges = null,
    IReadOnlyList<PlanMonthDto>? MonthLayers = null,
    LineType? LineType = null,
    IReadOnlyList<SeasonalVariationDto>? SeasonalVariations = null,
    IReadOnlyList<decimal>? StoredMonths = null,
    Guid? ProposalId = null,
    IReadOnlyList<decimal?>? Actuals = null,
    IReadOnlyList<bool>? StandIns = null,
    IReadOnlyList<VarianceBand>? Bands = null,
    IReadOnlyList<PlanPayersDto>? Payers = null);

/// <summary>
/// Who pays for a line in one month of a preview.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Payers">The members who pay, with the share each pays.</param>
/// <param name="Proposed">Whether a switched-on proposal changes who pays in this month.</param>
public sealed record PlanPayersDto(int Month, IReadOnlyList<PayerDto> Payers, bool Proposed);

/// <summary>
/// One month of a line in the plan.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Layers">The layers that shaped the month's amount, lowest first: <c>Baseline</c>, <c>YearlyChange</c>,
/// <c>ConditionalChange</c>, <c>SeasonalVariation</c>, <c>Event</c> or <c>Override</c>. Empty when nothing has planned the month.</param>
/// <param name="CalculatedAmount">What the layers beneath the override work out, in rand, when the month is overridden;
/// otherwise <see langword="null"/>.</param>
/// <param name="Proposed">In a preview, whether a switched-on proposal changes the line in this month.</param>
public sealed record PlanMonthDto(int Month, IReadOnlyList<string> Layers, decimal? CalculatedAmount, bool Proposed = false);

/// <summary>
/// The body of <c>PUT /api/budgets/{year}/lines/{id}/overrides/{month}</c>: the amount a month plans instead of what
/// the plan works out.
/// </summary>
/// <param name="Amount">The amount in rand, not below zero.</param>
public sealed record OverrideRequest(decimal Amount);

/// <summary>
/// An overridden month of a line.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Amount">What the month now plans, the override's amount, in rand.</param>
/// <param name="CalculatedAmount">What the plan works out for the month beneath the override, in rand.</param>
public sealed record OverrideDto(Guid LineId, int Month, decimal Amount, decimal CalculatedAmount);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/lines/{id}/yearly-changes</c>: a rise or fall in the line's baseline from a
/// month onwards, as a percentage or an amount.
/// </summary>
/// <param name="FromMonth">The month, from 1 to 12, the change starts in. It can't be before the current month.</param>
/// <param name="Percent">The percentage, such as 10 for +10%, not below -100. Give this or <paramref name="Amount"/>.</param>
/// <param name="Amount">The amount in rand, negative for a fall. Give this or <paramref name="Percent"/>.</param>
public sealed record YearlyChangeRequest(int FromMonth, decimal? Percent, decimal? Amount);

/// <summary>
/// A yearly change on a line, with the rate it keeps for year copy.
/// </summary>
/// <param name="Id">The yearly change's ID.</param>
/// <param name="LineId">The line's ID.</param>
/// <param name="FromMonth">The month, from 1 to 12, it starts in.</param>
/// <param name="Percent">The percentage, or <see langword="null"/> when it is an amount.</param>
/// <param name="Amount">The amount in rand, or <see langword="null"/> when it is a percentage.</param>
/// <param name="Months">What the line now plans for each month from the current month to December. It is empty when
/// the change was read rather than made.</param>
public sealed record YearlyChangeDto(
    Guid Id,
    Guid LineId,
    int FromMonth,
    decimal? Percent,
    decimal? Amount,
    IReadOnlyList<PlannedMonthDto> Months);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/lines/{id}/rental-shares</c>: a rental unit's share of an expense line, from
/// a month onwards.
/// </summary>
/// <param name="RentalUnitId">The rental unit the share belongs to.</param>
/// <param name="Percent">The percentage of the line, from 0 to 100. 0 ends the unit's share.</param>
/// <param name="FromMonth">The month, from 1 to 12, the share starts in. It can't be before the current month.</param>
public sealed record RentalShareRequest(Guid RentalUnitId, decimal Percent, int FromMonth);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/lines/{id}/payers</c>: who pays for a line, from a month onwards.
/// </summary>
/// <param name="FromMonth">The month, from 1 to 12, the split starts in. It can't be before the current month.</param>
/// <param name="Payers">The payers, with whole percentage shares that add up to 100.</param>
public sealed record PayersChangeRequest(int FromMonth, IReadOnlyList<PayerDto>? Payers);

/// <summary>
/// Who pays for a line from a month onwards.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="FromMonth">The month, from 1 to 12, the split starts in.</param>
/// <param name="Payers">The payers and their shares from that month until a later change.</param>
public sealed record PayersChangeDto(Guid LineId, int FromMonth, IReadOnlyList<PayerDto> Payers);

/// <summary>
/// A rental unit's share of an expense line, from a month onwards.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="RentalUnitId">The rental unit's ID.</param>
/// <param name="FromMonth">The month, from 1 to 12, the share starts in.</param>
/// <param name="Percent">The percentage of the line that belongs to the rental unit from that month onwards.</param>
public sealed record RentalShareDto(Guid LineId, Guid RentalUnitId, int FromMonth, decimal Percent);

/// <summary>
/// The body of <c>PUT /api/budgets/{year}/lines/{id}/event-amounts/{month}</c>: what an event line plans in a month.
/// </summary>
/// <param name="Amount">The amount in rand, not below zero.</param>
public sealed record EventAmountRequest(decimal Amount);

/// <summary>
/// An event line's amount in one month.
/// </summary>
/// <param name="LineId">The event line's ID.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Amount">What the month now plans, in rand.</param>
public sealed record EventAmountDto(Guid LineId, int Month, decimal Amount);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/lines/{id}/conditional-changes</c>: a rise or fall in the line's amount from
/// a trigger's month onwards, as a percentage or an amount.
/// </summary>
/// <param name="TriggerId">The trigger whose month the change starts in.</param>
/// <param name="Percent">The percentage, such as 10 for +10%, not below -100. Give this or <paramref name="Amount"/>.</param>
/// <param name="Amount">The amount in rand, negative for a fall. Give this or <paramref name="Percent"/>.</param>
public sealed record ConditionalChangeRequest(Guid TriggerId, decimal? Percent, decimal? Amount);

/// <summary>
/// A conditional change on a line.
/// </summary>
/// <param name="Id">The conditional change's ID.</param>
/// <param name="LineId">The line's ID.</param>
/// <param name="TriggerId">The trigger whose month it starts in.</param>
/// <param name="Percent">The percentage, or <see langword="null"/> when it is an amount.</param>
/// <param name="Amount">The amount in rand, or <see langword="null"/> when it is a percentage.</param>
/// <param name="Months">What the line now plans for each month from the current month to December. It is empty when
/// the change was read rather than made.</param>
public sealed record ConditionalChangeDto(
    Guid Id,
    Guid LineId,
    Guid TriggerId,
    decimal? Percent,
    decimal? Amount,
    IReadOnlyList<PlannedMonthDto> Months);

/// <summary>
/// The trigger a batch of triggered changes follows: found by name, or created.
/// </summary>
/// <param name="Name">The trigger's name. Spaces around it are ignored, and so is case, when finding it.</param>
/// <param name="ExpectedMonth">The month, from 1 to 12, it is expected in.</param>
public sealed record TriggeredChangeTrigger(string? Name, int ExpectedMonth);

/// <summary>
/// One triggered change of a batch: the line, and the rate it changes by when the trigger happens.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Percent">The percentage, not below -100. Give this or <paramref name="Amount"/>.</param>
/// <param name="Amount">The amount in rand, negative for a fall. Give this or <paramref name="Percent"/>.</param>
public sealed record TriggeredChangeBatchItem(Guid LineId, decimal? Percent, decimal? Amount);

/// <summary>
/// What a batch did for one item: the conditional change (new, or the identical one already on the line) and whether it
/// was added.
/// </summary>
/// <param name="Change">The change, with what its line now plans from the current month.</param>
/// <param name="Created"><see langword="false"/> when an identical change was already on the line and nothing was added.</param>
public sealed record TriggeredChangeBatchResult(ConditionalChangeDto Change, bool Created);

/// <summary>
/// What a batch of triggered changes did: the trigger, whether it was created, and an answer for each item.
/// </summary>
/// <param name="Trigger">The trigger every change follows.</param>
/// <param name="TriggerCreated"><see langword="true"/> when the call created the trigger.</param>
/// <param name="Items">An answer for each item, in order.</param>
public sealed record TriggeredChangesResult(
    TriggerDto Trigger,
    bool TriggerCreated,
    IReadOnlyList<TriggeredChangeBatchResult> Items);

/// <summary>
/// An item of a batch of triggered changes that was refused.
/// </summary>
/// <param name="Index">The item's position in the batch, from 0.</param>
/// <param name="LineId">The line the item was for.</param>
/// <param name="Error">Why it was refused.</param>
public sealed record TriggeredChangeRefusal(int Index, Guid LineId, BudgetError Error);

/// <summary>
/// Error indicating a batch of triggered changes had refused items, so none of it was saved.
/// </summary>
/// <param name="refusals">Every refused item.</param>
public sealed class TriggeredChangesRefusedError(IReadOnlyList<TriggeredChangeRefusal> refusals)
    : BudgetError("Budget.Refused", "Nothing was saved: some triggered changes were refused.")
{
    /// <summary>
    /// Gets every refused item.
    /// </summary>
    public IReadOnlyList<TriggeredChangeRefusal> Refusals { get; } = refusals;
}

/// <summary>
/// Error indicating the budget already has a trigger of the name in another month, so the call can't use it or add one.
/// </summary>
/// <param name="name">The existing trigger's name.</param>
/// <param name="existingMonth">The month the existing trigger is expected in.</param>
public sealed class TriggerNameInOtherMonthError(string name, int existingMonth)
    : BudgetError("Budget.TriggerNameInOtherMonth", $"The budget already has a trigger named '{name}' expected in month {existingMonth}.")
{
    /// <summary>
    /// Gets the existing trigger's name.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Gets the month the existing trigger is expected in.
    /// </summary>
    public int ExistingMonth { get; } = existingMonth;
}

/// <summary>
/// Error indicating a triggered change on an event line, which plans its own amounts in chosen months and so has
/// nothing for a trigger to change.
/// </summary>
/// <param name="lineId">The line.</param>
public sealed class TriggeredChangeOnEventLineError(LineId lineId)
    : BudgetError("Budget.TriggeredChangeOnEventLine", "An event line plans its own amounts in chosen months, so a triggered change would have no effect.")
{
    /// <summary>
    /// Gets the line.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// What a batch removal did for one adjustment: the line it was on, which kind it was, and what the line now plans.
/// </summary>
/// <param name="Id">The ID of the seasonal variation or conditional change that was removed.</param>
/// <param name="LineId">The line it was on.</param>
/// <param name="Kind">Which kind it was: <c>seasonalVariation</c> or <c>triggeredChange</c>.</param>
/// <param name="Months">What the line now plans for each month from the current month to December.</param>
public sealed record AdjustmentRemovalResult(Guid Id, Guid LineId, string Kind, IReadOnlyList<PlannedMonthDto> Months);

/// <summary>
/// Error indicating an ID is neither a seasonal variation nor a conditional change of the budget.
/// </summary>
/// <param name="id">The ID that was refused.</param>
public sealed class AdjustmentNotFoundError(Guid id)
    : BudgetError("Budget.AdjustmentNotFound", $"No seasonal variation or triggered change {id} exists in this year's budget.")
{
    /// <summary>
    /// Gets the ID that was refused.
    /// </summary>
    public Guid Id { get; } = id;
}

/// <summary>
/// Error indicating a batch removal had IDs that are not adjustments of the budget, so none of it was saved.
/// </summary>
/// <param name="refusals">Every refused ID.</param>
public sealed class AdjustmentRemovalRefusedError(IReadOnlyList<AdjustmentNotFoundError> refusals)
    : BudgetError("Budget.Refused", "Nothing was saved: some IDs are not seasonal variations or triggered changes of this budget.")
{
    /// <summary>
    /// Gets every refused ID.
    /// </summary>
    public IReadOnlyList<AdjustmentNotFoundError> Refusals { get; } = refusals;
}

/// <summary>
/// The body of <c>POST /api/budgets/{year}/lines/{id}/seasonal-variations</c>: a rise or fall in the line's amount in
/// chosen months only, as a percentage or an amount.
/// </summary>
/// <param name="Months">The months, each from 1 to 12, at least one and none twice. At least one can't be before the
/// current month; one that is applies to its open months only.</param>
/// <param name="Percent">The percentage, such as 25 for +25%, not below -100. Give this or <paramref name="Amount"/>.</param>
/// <param name="Amount">The amount in rand, negative for a fall. Give this or <paramref name="Percent"/>.</param>
public sealed record SeasonalVariationRequest(IReadOnlyList<int>? Months, decimal? Percent, decimal? Amount);

/// <summary>
/// One seasonal variation of a batch: what to add, and the line to add it to.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Request">The months it shapes, and its percentage or amount.</param>
public sealed record SeasonalVariationBatchItem(Guid LineId, SeasonalVariationRequest Request);

/// <summary>
/// What a batch did for one item: the variation (new, or the identical one already on the line) and whether it was
/// added.
/// </summary>
/// <param name="Variation">The variation, with what its line now plans from the current month.</param>
/// <param name="Created"><see langword="false"/> when an identical variation was already on the line and nothing was added.</param>
public sealed record SeasonalVariationBatchResult(SeasonalVariationDto Variation, bool Created);

/// <summary>
/// An item of a batch that was refused.
/// </summary>
/// <param name="Index">The item's position in the batch, from 0.</param>
/// <param name="LineId">The line the item was for.</param>
/// <param name="Error">Why it was refused.</param>
public sealed record SeasonalVariationRefusal(int Index, Guid LineId, BudgetError Error);

/// <summary>
/// Error indicating a batch of seasonal variations had refused items, so none of it was saved.
/// </summary>
/// <param name="refusals">Every refused item.</param>
public sealed class SeasonalVariationsRefusedError(IReadOnlyList<SeasonalVariationRefusal> refusals)
    : BudgetError("Budget.Refused", "Nothing was saved: some seasonal variations were refused.")
{
    /// <summary>
    /// Gets every refused item.
    /// </summary>
    public IReadOnlyList<SeasonalVariationRefusal> Refusals { get; } = refusals;
}

/// <summary>
/// A seasonal variation on a line, with the rate it keeps for year copy.
/// </summary>
/// <param name="Id">The seasonal variation's ID.</param>
/// <param name="LineId">The line's ID.</param>
/// <param name="Months">The months, each from 1 to 12, it shapes, earliest first.</param>
/// <param name="Percent">The percentage, or <see langword="null"/> when it is an amount.</param>
/// <param name="Amount">The amount in rand, or <see langword="null"/> when it is a percentage.</param>
/// <param name="PlannedMonths">What the line now plans for each month from the current month to December. It is empty
/// when the variation was read rather than made.</param>
public sealed record SeasonalVariationDto(
    Guid Id,
    Guid LineId,
    IReadOnlyList<int> Months,
    decimal? Percent,
    decimal? Amount,
    IReadOnlyList<PlannedMonthDto> PlannedMonths);

/// <summary>
/// A month of a budget year as a table, from <c>GET /api/budgets/{year}/months/{month}</c>. Nothing in it is stored:
/// the judgements depend on the current month.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="State">Whether the month is <c>Frozen</c> (over), <c>Current</c> or <c>Ahead</c>.</param>
/// <param name="LineTypes">The lines per line type, in the order fixed, variable, provision, event. A type with no
/// lines is left out.</param>
/// <param name="Categories">Every category, each top-level one followed by its subcategories, by name.</param>
/// <param name="Net">The month's net.</param>
public sealed record MonthTableDto(
    int Year,
    int Month,
    BudgetMonthState State,
    IReadOnlyList<MonthLineTypeDto> LineTypes,
    IReadOnlyList<MonthCategoryDto> Categories,
    MonthNetDto Net);

/// <summary>
/// The lines of one line type in a month's table.
/// </summary>
/// <param name="LineType">The line type.</param>
/// <param name="Lines">Its lines, by name.</param>
public sealed record MonthLineTypeDto(LineType LineType, IReadOnlyList<MonthLineDto> Lines);

/// <summary>
/// A line in a month's table.
/// </summary>
/// <param name="Id">The line's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="CategoryId">The lowest-level category it is in.</param>
/// <param name="Direction">Whether it is income or an expense.</param>
/// <param name="Planned">What it plans for the month, in rand.</param>
/// <param name="Actual">Its actual for the month, in rand: what is recorded, or the plan standing in.
/// <see langword="null"/> when an unsorted split on its category turns the stand-in off.</param>
/// <param name="IsStandIn">Whether <paramref name="Actual"/> is the plan standing in.</param>
/// <param name="Variance">The actual less the plan, or <see langword="null"/> when there is no actual.</param>
/// <param name="YearToDatePlanned">What it plans from January to this month.</param>
/// <param name="YearToDateActual">Its actuals from January to this month, stand-ins counted.</param>
/// <param name="Band">How it is judged: <c>NotKnown</c>, <c>OnPlan</c>, <c>Better</c>, <c>Worse</c> or
/// <c>WellWorse</c>. A line under an unsorted split on its category isn't judged.</param>
/// <param name="Text">What is off, such as <c>R270 over to date</c>, or <see langword="null"/> when there is nothing
/// to say.</param>
public sealed record MonthLineDto(
    Guid Id,
    string Name,
    Guid CategoryId,
    LineDirection Direction,
    decimal Planned,
    decimal? Actual,
    bool IsStandIn,
    decimal? Variance,
    decimal YearToDatePlanned,
    decimal YearToDateActual,
    VarianceBand Band,
    string? Text);

/// <summary>
/// A category in a month's table. Its figures are in its <paramref name="Direction"/>: an expense category shows what
/// is spent, not a negative.
/// </summary>
/// <param name="Id">The category's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ParentId">The top-level category it sits under, or <see langword="null"/> when it is top-level.</param>
/// <param name="Direction">Income when its lines plan more income than expenses, otherwise expense.</param>
/// <param name="Planned">What it plans for the month, in rand.</param>
/// <param name="Actual">Its actuals for the month, stand-ins and unsorted payments counted.</param>
/// <param name="Variance">The actual less the plan.</param>
/// <param name="YearToDatePlanned">What it plans from January to this month.</param>
/// <param name="YearToDateActual">Its actuals from January to this month.</param>
/// <param name="Unsorted">What is unsorted on it in this month, or <see langword="null"/> when nothing is.</param>
/// <param name="Band">Its total against its total plan. It has no judgement text of its own.</param>
/// <param name="Text">How much is unsorted, such as <c>R500 unsorted</c>, or <see langword="null"/>.</param>
public sealed record MonthCategoryDto(
    Guid Id,
    string Name,
    Guid? ParentId,
    LineDirection Direction,
    decimal Planned,
    decimal Actual,
    decimal Variance,
    decimal YearToDatePlanned,
    decimal YearToDateActual,
    decimal? Unsorted,
    VarianceBand Band,
    string? Text);

/// <summary>
/// A month's net: income less expenses, in rand.
/// </summary>
/// <param name="Planned">What the month plans.</param>
/// <param name="Actual">The month's actuals, stand-ins and unsorted payments counted.</param>
/// <param name="Variance">The actual less the plan.</param>
/// <param name="YearToDatePlanned">What is planned from January to this month.</param>
/// <param name="YearToDateActual">The actuals from January to this month.</param>
/// <param name="Band">The net's band, higher than planned being better. <c>NotKnown</c> until the month is over.</param>
public sealed record MonthNetDto(
    decimal Planned,
    decimal Actual,
    decimal Variance,
    decimal YearToDatePlanned,
    decimal YearToDateActual,
    VarianceBand Band);
