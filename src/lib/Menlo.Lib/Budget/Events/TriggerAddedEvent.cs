using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a trigger is added to a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="TriggerId">The trigger added.</param>
/// <param name="ExpectedMonth">The month, from 1 to 12, it is expected in.</param>
public sealed record TriggerAddedEvent(BudgetId BudgetId, TriggerId TriggerId, int ExpectedMonth) : IDomainEvent;
