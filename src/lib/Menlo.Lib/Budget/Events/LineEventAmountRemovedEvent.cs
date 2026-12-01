using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when an event line's amount in one month is removed, so the month plans R0 again.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The event line.</param>
/// <param name="Month">The month, from 1 to 12, whose amount was removed.</param>
public sealed record LineEventAmountRemovedEvent(BudgetId BudgetId, LineId LineId, int Month) : IDomainEvent;
