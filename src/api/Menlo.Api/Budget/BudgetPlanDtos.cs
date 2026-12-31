using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using System.Text.Json.Serialization;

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
/// <param name="Triggers">The triggers as the applied proposals leave them, or as the budget has them when none is
/// switched on. The budget page reads them; they aren't part of the JSON.</param>
public sealed record PlanDto(
    int Year,
    IReadOnlyList<PlanCategoryDto> Categories,
    IReadOnlyList<PreviewProposalDto>? Proposals = null,
    [property: JsonIgnore] IReadOnlyList<PreviewTriggerDto>? Triggers = null);

/// <summary>
/// A trigger as the plan or a preview has it.
/// </summary>
/// <param name="Trigger">The trigger, with the name and month the applied proposals give it.</param>
/// <param name="ProposalId">The proposal a new trigger is staged in, or <see langword="null"/> for a trigger of the
/// budget.</param>
/// <param name="StoredName">The name the budget has, or <see langword="null"/> for a new trigger.</param>
/// <param name="StoredMonth">The month the budget has, or <see langword="null"/> for a new trigger.</param>
public sealed record PreviewTriggerDto(TriggerDto Trigger, Guid? ProposalId, string? StoredName, int? StoredMonth);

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
/// months or the same trigger, or its percentages would make a line follow itself.
/// </summary>
/// <param name="ProposalId">The proposal it clashes with, or <see langword="null"/> when its percentages already make a
/// loop with the plan's own.</param>
/// <param name="ProposalName">That proposal's name.</param>
/// <param name="LineId">The line both change, or the line that would follow itself; <see langword="null"/> when both
/// change a trigger.</param>
/// <param name="LineName">The line's name, or <see langword="null"/> when both change a trigger.</param>
/// <param name="Months">The months, from 1 to 12, both change it in, earliest first; every open month for a
/// line that would follow itself.</param>
/// <param name="Loop">Whether it is blocked because the line would follow itself.</param>
/// <param name="TriggerId">The trigger both change, or <see langword="null"/> when they clash over a line.</param>
/// <param name="TriggerName">The name the budget has for that trigger.</param>
public sealed record ProposalConflictDto(
    Guid? ProposalId,
    string? ProposalName,
    Guid? LineId,
    string? LineName,
    IReadOnlyList<int> Months,
    bool Loop = false,
    Guid? TriggerId = null,
    string? TriggerName = null);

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
/// <param name="UnsortedIncome">For each of the twelve months, how much of <paramref name="Unsorted"/> is income, or
/// <see langword="null"/> for a month with none. <see langword="null"/> altogether for a category with no unsorted
/// income in the year.</param>
public sealed record PlanCategoryDto(
    Guid Id,
    string Name,
    Guid? ParentId,
    bool IsSetUp,
    IReadOnlyList<PlanLineDto> Lines,
    IReadOnlyList<decimal?>? Unsorted = null,
    IReadOnlyList<decimal?>? UnsortedIncome = null);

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
/// <param name="Payers">In a preview, for a line a switched-on proposal changes who pays for, or a new line a
/// proposal stages, who pays in each of the twelve months, January first; otherwise <see langword="null"/>.</param>
/// <param name="TriggeredPayers">The line's triggered who-pays changes, earliest trigger month first.</param>
/// <param name="TriggeredRentalShares">The line's triggered rental shares, earliest trigger month first.</param>
/// <param name="Percentage">What the line plans as a percentage of its base each month, or <see langword="null"/> when it
/// plans typed amounts.</param>
/// <param name="RentalShares">In a preview, for a line whose rental shares a switched-on proposal changes, how much of it
/// each rental unit carries in each of the twelve months, January first; otherwise <see langword="null"/>.</param>
/// <param name="Stored">The changes the stored plan has on the line, or <see langword="null"/> for a line a proposal
/// stages. Not part of the JSON.</param>
/// <param name="Inflation">Whether the line follows inflation and how year copy raised it, or <see langword="null"/> for a
/// line a proposal stages. Not part of the JSON.</param>
/// <param name="HomeLoan">What the home loan uses the line for, or <see langword="null"/> when it isn't one of the loan's.
/// Not part of the JSON.</param>
/// <param name="FollowsKnownTax">Whether the line is a payslip's tax worked out from its last known tax. Not part of the
/// JSON.</param>
/// <param name="FollowsPackage">Whether the line is the cash or a fund of its payslip's package. Not part of the
/// JSON.</param>
/// <param name="FollowsHourlyRate">Whether the line is the pay its payslip's hourly rate works out. Not part of the
/// JSON.</param>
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
    IReadOnlyList<PlanPayersDto>? Payers = null,
    IReadOnlyList<TriggeredPayersDto>? TriggeredPayers = null,
    IReadOnlyList<TriggeredRentalShareDto>? TriggeredRentalShares = null,
    PercentageDto? Percentage = null,
    IReadOnlyList<PlanRentalSharesDto>? RentalShares = null,
    [property: JsonIgnore] StoredChangesDto? Stored = null,
    [property: JsonIgnore] LineInflationDto? Inflation = null,
    [property: JsonIgnore] HomeLoanLineKind? HomeLoan = null,
    [property: JsonIgnore] bool FollowsKnownTax = false,
    [property: JsonIgnore] bool FollowsPackage = false,
    [property: JsonIgnore] bool FollowsHourlyRate = false)
{
    /// <summary>Whether the home loan works out what the line plans.</summary>
    [JsonIgnore]
    public bool IsWorkedOutByHomeLoan => HomeLoan is HomeLoanLineKind.Interest or HomeLoanLineKind.Capital;

    /// <summary>Whether what the line plans is worked out, so it takes no typed amounts.</summary>
    [JsonIgnore]
    public bool IsWorkedOut => Percentage is not null || IsWorkedOutByHomeLoan || FollowsKnownTax || FollowsPackage || FollowsHourlyRate;
}

/// <summary>
/// How a line stands with inflation.
/// </summary>
/// <param name="CanFollow">Whether it can follow inflation. A line that Menlo works out can't.</param>
/// <param name="Follows">Whether it does: year copy raises it in January.</param>
/// <param name="Rises">The amounts year copy raised that nobody has typed over, by month: January's for a line with a
/// baseline, one for each amount of an event line.</param>
public sealed record LineInflationDto(bool CanFollow, bool Follows, IReadOnlyList<LineRiseDto> Rises);

/// <summary>
/// An amount year copy raised with inflation.
/// </summary>
/// <param name="Month">The month it starts in, or the month of an event line's amount.</param>
/// <param name="Amount">The amount after the rise.</param>
/// <param name="From">The amount before it.</param>
/// <param name="Percent">The inflation, such as 5 for 5%.</param>
public sealed record LineRiseDto(int Month, decimal Amount, decimal From, decimal Percent);

/// <summary>
/// The changes the stored plan has on a line, whatever the proposals of a preview add or remove.
/// </summary>
/// <param name="Overrides">The amount of each overridden month, by month.</param>
/// <param name="EventAmounts">An event line's amount in each month that has one, by month.</param>
/// <param name="YearlyChanges">The yearly changes.</param>
/// <param name="SeasonalVariations">The seasonal variations.</param>
/// <param name="ConditionalChanges">The conditional changes.</param>
/// <param name="TriggeredPayers">The triggered who-pays changes.</param>
/// <param name="TriggeredRentalShares">The triggered rental shares.</param>
public sealed record StoredChangesDto(
    IReadOnlyDictionary<int, decimal> Overrides,
    IReadOnlyDictionary<int, decimal> EventAmounts,
    IReadOnlyList<YearlyChangeDto> YearlyChanges,
    IReadOnlyList<SeasonalVariationDto> SeasonalVariations,
    IReadOnlyList<ConditionalChangeDto> ConditionalChanges,
    IReadOnlyList<TriggeredPayersDto> TriggeredPayers,
    IReadOnlyList<TriggeredRentalShareDto> TriggeredRentalShares)
{
    /// <summary>Whether the stored plan has the change a removal would name.</summary>
    public bool Has(RemovedChangeDto change) => change.Kind switch
    {
        ProposalChangeKind.Override => change.Month is { } month && Overrides.ContainsKey(month),
        ProposalChangeKind.EventAmount => change.Month is { } month && EventAmounts.ContainsKey(month),
        ProposalChangeKind.YearlyChange => YearlyChanges.Any(y => y.Id == change.Id),
        ProposalChangeKind.SeasonalVariation => SeasonalVariations.Any(v => v.Id == change.Id),
        ProposalChangeKind.ConditionalChange => ConditionalChanges.Any(c => c.Id == change.Id),
        ProposalChangeKind.TriggeredPayers => TriggeredPayers.Any(p => p.Id == change.Id),
        ProposalChangeKind.TriggeredRentalShare => TriggeredRentalShares.Any(s => s.Id == change.Id),
        _ => false
    };
}

/// <summary>
/// How much of a line its rental units carry in one month of a preview.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Shares">The rental units that carry some of it, each with its percentage.</param>
public sealed record PlanRentalSharesDto(int Month, IReadOnlyList<RentalUnitShareDto> Shares);

/// <summary>
/// The percentage of a line a rental unit carries in a month.
/// </summary>
/// <param name="RentalUnitId">The rental unit.</param>
/// <param name="Percent">The percentage of the line.</param>
public sealed record RentalUnitShareDto(Guid RentalUnitId, decimal Percent);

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
/// The body of <c>POST /api/budgets/{year}/lines/{id}/triggered-payers</c>: a whole split of who pays that starts in a
/// trigger's month and moves with the trigger.
/// </summary>
/// <param name="TriggerId">The trigger whose month the split starts in.</param>
/// <param name="Payers">The payers, with whole percentage shares from 1 to 100 that add up to 100.</param>
public sealed record TriggeredPayersRequest(Guid TriggerId, IReadOnlyList<PayerDto>? Payers);

/// <summary>
/// A triggered who-pays change on a line.
/// </summary>
/// <param name="Id">The change's ID.</param>
/// <param name="LineId">The line's ID.</param>
/// <param name="TriggerId">The trigger whose month the split starts in.</param>
/// <param name="Payers">The split.</param>
public sealed record TriggeredPayersDto(Guid Id, Guid LineId, Guid TriggerId, IReadOnlyList<PayerDto> Payers);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/lines/{id}/triggered-rental-shares</c>: a rental unit's share of an expense
/// line that starts in a trigger's month and moves with the trigger.
/// </summary>
/// <param name="TriggerId">The trigger whose month the share starts in.</param>
/// <param name="RentalUnitId">The rental unit the share belongs to.</param>
/// <param name="Percent">The percentage of the line, from 0 to 100. 0 ends the unit's share.</param>
public sealed record TriggeredRentalShareRequest(Guid TriggerId, Guid RentalUnitId, decimal Percent);

/// <summary>
/// A triggered rental share on a line.
/// </summary>
/// <param name="Id">The share's ID.</param>
/// <param name="LineId">The line's ID.</param>
/// <param name="TriggerId">The trigger whose month the share starts in.</param>
/// <param name="RentalUnitId">The rental unit the share belongs to.</param>
/// <param name="Percent">The percentage of the line.</param>
public sealed record TriggeredRentalShareDto(Guid Id, Guid LineId, Guid TriggerId, Guid RentalUnitId, decimal Percent);

/// <summary>
/// What adding one conditional change of a list did: the change (new, or the identical one already on the line) and
/// whether it was added.
/// </summary>
/// <param name="Change">The change, with what its line now plans from the current month.</param>
/// <param name="Created"><see langword="false"/> when an identical change was already on the line and nothing was added.</param>
public sealed record ConditionalChangeBatchResult(ConditionalChangeDto Change, bool Created);

/// <summary>
/// Which kind of change a line holds that an ID names.
/// </summary>
public enum AdjustmentKind
{
    /// <summary>A seasonal variation.</summary>
    SeasonalVariation,

    /// <summary>A conditional change that follows a trigger.</summary>
    ConditionalChange,

    /// <summary>A yearly change.</summary>
    YearlyChange,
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
    MonthNetDto Net)
{
    /// <summary>
    /// Lays out a month's table as it is read.
    /// </summary>
    /// <param name="table">The month's table.</param>
    public static MonthTableDto From(MonthTable table)
    {
        return new MonthTableDto(
            table.Year,
            table.Month,
            table.State,
            [
                .. table.Lines
                    .GroupBy(line => line.LineType)
                    .Select(group => new MonthLineTypeDto(
                        group.Key,
                        [
                            .. group.Select(line => new MonthLineDto(
                                line.LineId.Value,
                                line.Name,
                                line.CategoryId.Value,
                                line.Direction,
                                line.Planned,
                                line.Actual,
                                line.IsStandIn,
                                line.Variance,
                                line.YearToDatePlanned,
                                line.YearToDateActual,
                                line.Band,
                                line.Text,
                                line.StoredPlanned,
                                line.StoredYearToDatePlanned,
                                line.ProposalId?.Value))
                        ]))
            ],
            [
                .. table.Categories.Select(category => new MonthCategoryDto(
                    category.CategoryId.Value,
                    category.Name,
                    category.ParentId?.Value,
                    category.Direction,
                    category.Planned,
                    category.Actual,
                    category.Variance,
                    category.YearToDatePlanned,
                    category.YearToDateActual,
                    category.Unsorted,
                    category.Band,
                    category.Text,
                    category.StoredPlanned,
                    category.StoredYearToDatePlanned,
                    category.UnsortedIncome))
            ],
            new MonthNetDto(
                table.Net.Planned,
                table.Net.Actual,
                table.Net.Variance,
                table.Net.YearToDatePlanned,
                table.Net.YearToDateActual,
                table.Net.Band,
                table.Net.StoredPlanned,
                table.Net.StoredYearToDatePlanned));
    }
}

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
/// <param name="StoredPlanned">In a preview, what the plan stores for the month when a proposal changes it; otherwise
/// <see langword="null"/>.</param>
/// <param name="StoredYearToDatePlanned">In a preview, what the plan stores from January to this month when a proposal
/// changes it; otherwise <see langword="null"/>.</param>
/// <param name="ProposalId">The proposal a new line is staged in, or <see langword="null"/> for a line of the plan.</param>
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
    string? Text,
    decimal? StoredPlanned = null,
    decimal? StoredYearToDatePlanned = null,
    Guid? ProposalId = null);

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
/// <param name="StoredPlanned">In a preview, what the plan stores for the month when a proposal changes it; otherwise
/// <see langword="null"/>.</param>
/// <param name="StoredYearToDatePlanned">In a preview, what the plan stores from January to this month when a proposal
/// changes it; otherwise <see langword="null"/>.</param>
/// <param name="UnsortedIncome">How much of <paramref name="Unsorted"/> is income, or <see langword="null"/> when none
/// is.</param>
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
    string? Text,
    decimal? StoredPlanned = null,
    decimal? StoredYearToDatePlanned = null,
    decimal? UnsortedIncome = null);

/// <summary>
/// A month's net: income less expenses, in rand.
/// </summary>
/// <param name="Planned">What the month plans.</param>
/// <param name="Actual">The month's actuals, stand-ins and unsorted payments counted.</param>
/// <param name="Variance">The actual less the plan.</param>
/// <param name="YearToDatePlanned">What is planned from January to this month.</param>
/// <param name="YearToDateActual">The actuals from January to this month.</param>
/// <param name="Band">The net's band, higher than planned being better. <c>NotKnown</c> until the month is over.</param>
/// <param name="StoredPlanned">In a preview, what the plan stores for the month when a proposal changes it; otherwise
/// <see langword="null"/>.</param>
/// <param name="StoredYearToDatePlanned">In a preview, what the plan stores from January to this month when a proposal
/// changes it; otherwise <see langword="null"/>.</param>
public sealed record MonthNetDto(
    decimal Planned,
    decimal Actual,
    decimal Variance,
    decimal YearToDatePlanned,
    decimal YearToDateActual,
    VarianceBand Band,
    decimal? StoredPlanned = null,
    decimal? StoredYearToDatePlanned = null);
