using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when the override on one month of a budget line is removed, so the month plans its calculated
/// amount again.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line.</param>
/// <param name="Month">The month, from 1 to 12, whose override was removed.</param>
public sealed record LineOverrideRemovedEvent(BudgetId BudgetId, LineId LineId, int Month) : IDomainEvent;
