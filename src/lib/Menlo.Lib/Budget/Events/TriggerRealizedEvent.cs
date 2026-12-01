using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a trigger is marked as happened.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="TriggerId">The trigger realized.</param>
public sealed record TriggerRealizedEvent(BudgetId BudgetId, TriggerId TriggerId) : IDomainEvent;
