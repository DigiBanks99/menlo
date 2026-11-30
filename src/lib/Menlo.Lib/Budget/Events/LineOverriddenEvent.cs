using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when one month of a budget line is overridden.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line overridden.</param>
/// <param name="Month">The month, from 1 to 12, overridden.</param>
public sealed record LineOverriddenEvent(BudgetId BudgetId, LineId LineId, int Month) : IDomainEvent;
