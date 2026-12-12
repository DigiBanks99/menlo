using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a trigger year copy folded into next year's budget is put back as expected.
/// </summary>
/// <param name="BudgetId">The ID of next year's budget.</param>
/// <param name="FoldedTriggerId">The folded trigger put back.</param>
/// <param name="TriggerId">The expected trigger that took its place.</param>
public sealed record TriggerUnfoldedEvent(BudgetId BudgetId, FoldedTriggerId FoldedTriggerId, TriggerId TriggerId) : IDomainEvent;
