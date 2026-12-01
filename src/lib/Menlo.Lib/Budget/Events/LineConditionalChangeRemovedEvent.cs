using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a conditional change is removed from a budget line.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="ConditionalChangeId">The conditional change removed.</param>
public sealed record LineConditionalChangeRemovedEvent(BudgetId BudgetId, LineId LineId, ConditionalChangeId ConditionalChangeId)
    : IDomainEvent;
