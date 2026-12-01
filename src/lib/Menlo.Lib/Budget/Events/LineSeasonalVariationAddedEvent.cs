using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a seasonal variation is added to a budget line.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="SeasonalVariationId">The seasonal variation added.</param>
/// <param name="Months">The months, each from 1 to 12, it shapes.</param>
public sealed record LineSeasonalVariationAddedEvent(
    BudgetId BudgetId,
    LineId LineId,
    SeasonalVariationId SeasonalVariationId,
    IReadOnlyList<int> Months) : IDomainEvent;
