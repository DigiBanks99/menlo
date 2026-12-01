using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a trigger is removed from a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="TriggerId">The trigger removed.</param>
public sealed record TriggerRemovedEvent(BudgetId BudgetId, TriggerId TriggerId) : IDomainEvent;
