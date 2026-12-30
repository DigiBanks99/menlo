using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when the household chooses that a budget line follows inflation, or no longer does.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="Follows">Whether the line now follows inflation.</param>
public sealed record LineInflationChangedEvent(BudgetId BudgetId, LineId LineId, bool Follows) : IDomainEvent;
