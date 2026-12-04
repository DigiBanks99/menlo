using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a rental unit's share of an expense line is set from a month onwards.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line shared.</param>
/// <param name="RentalUnitId">The rental unit the share belongs to.</param>
/// <param name="FromMonth">The month, from 1 to 12, the share starts in.</param>
/// <param name="Percent">The percentage of the line that belongs to the rental unit.</param>
public sealed record LineRentalShareSetEvent(BudgetId BudgetId, LineId LineId, RentalUnitId RentalUnitId, int FromMonth, decimal Percent)
    : IDomainEvent;
