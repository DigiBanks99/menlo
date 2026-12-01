using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a seasonal variation is removed from a budget line.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="SeasonalVariationId">The seasonal variation removed.</param>
public sealed record LineSeasonalVariationRemovedEvent(BudgetId BudgetId, LineId LineId, SeasonalVariationId SeasonalVariationId)
    : IDomainEvent;
