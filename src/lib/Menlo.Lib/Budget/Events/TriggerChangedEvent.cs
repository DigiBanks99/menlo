using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a trigger is renamed or moved to another month.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="TriggerId">The trigger changed.</param>
/// <param name="ExpectedMonth">The month, from 1 to 12, it is now expected in.</param>
public sealed record TriggerChangedEvent(BudgetId BudgetId, TriggerId TriggerId, int ExpectedMonth) : IDomainEvent;
