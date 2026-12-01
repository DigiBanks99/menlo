using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a yearly change is added to a budget line.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="YearlyChangeId">The yearly change added.</param>
/// <param name="FromMonth">The month, from 1 to 12, it starts in.</param>
public sealed record LineYearlyChangeAddedEvent(BudgetId BudgetId, LineId LineId, YearlyChangeId YearlyChangeId, int FromMonth)
    : IDomainEvent;
