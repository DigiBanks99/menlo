using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when an event line is given an amount in one month.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The event line.</param>
/// <param name="Month">The month, from 1 to 12, given an amount.</param>
public sealed record LineEventAmountSetEvent(BudgetId BudgetId, LineId LineId, int Month) : IDomainEvent;
