using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a trigger that had happened is put back to expected.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="TriggerId">The trigger put back.</param>
public sealed record TriggerUnrealizedEvent(BudgetId BudgetId, TriggerId TriggerId) : IDomainEvent;
