using Menlo.Lib.Budget.Entities;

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
/// A year's plan: its categories with their lines and what each line plans for each month.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Categories">Every category, each top-level one followed by its subcategories, by name.</param>
public sealed record PlanDto(int Year, IReadOnlyList<PlanCategoryDto> Categories);

/// <summary>
/// A category in the plan.
/// </summary>
/// <param name="Id">The category's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ParentId">The top-level category it sits under, or <see langword="null"/> when it is top-level.</param>
/// <param name="IsSetUp">Whether its form has been saved at least once.</param>
/// <param name="Lines">The lines in it, by name. Only a lowest-level category has any.</param>
public sealed record PlanCategoryDto(Guid Id, string Name, Guid? ParentId, bool IsSetUp, IReadOnlyList<PlanLineDto> Lines);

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
    IReadOnlyList<SeasonalVariationDto>? SeasonalVariations = null);

/// <summary>
/// One month of a line in the plan.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Layers">The layers that shaped the month's amount, lowest first: <c>Baseline</c>, <c>YearlyChange</c>,
/// <c>ConditionalChange</c>, <c>SeasonalVariation</c>, <c>Event</c> or <c>Override</c>. Empty when nothing has planned the month.</param>
/// <param name="CalculatedAmount">What the layers beneath the override work out, in rand, when the month is overridden;
/// otherwise <see langword="null"/>.</param>
public sealed record PlanMonthDto(int Month, IReadOnlyList<string> Layers, decimal? CalculatedAmount);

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
/// The body of <c>POST /api/budgets/{year}/lines/{id}/seasonal-variations</c>: a rise or fall in the line's amount in
/// chosen months only, as a percentage or an amount.
/// </summary>
/// <param name="Months">The months, each from 1 to 12, at least one and none twice. At least one can't be before the
/// current month; one that is applies to its open months only.</param>
/// <param name="Percent">The percentage, such as 25 for +25%, not below -100. Give this or <paramref name="Amount"/>.</param>
/// <param name="Amount">The amount in rand, negative for a fall. Give this or <paramref name="Percent"/>.</param>
public sealed record SeasonalVariationRequest(IReadOnlyList<int>? Months, decimal? Percent, decimal? Amount);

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
