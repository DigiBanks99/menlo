using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a triggered who-pays change is removed from a budget line.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="EffectId">The effect added or removed.</param>
/// <param name="TriggerId">The trigger it follows.</param>
public sealed record LineTriggeredPayersRemovedEvent(
    BudgetId BudgetId,
    LineId LineId,
    TriggeredPayerChangeId EffectId,
    TriggerId TriggerId) : IDomainEvent;
