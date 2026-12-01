using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a conditional change is added to a budget line.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="ConditionalChangeId">The conditional change added.</param>
/// <param name="TriggerId">The trigger it follows.</param>
public sealed record LineConditionalChangeAddedEvent(
    BudgetId BudgetId,
    LineId LineId,
    ConditionalChangeId ConditionalChangeId,
    TriggerId TriggerId) : IDomainEvent;
