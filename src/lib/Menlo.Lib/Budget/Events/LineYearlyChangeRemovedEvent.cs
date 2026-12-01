using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a yearly change is removed from a budget line.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line changed.</param>
/// <param name="YearlyChangeId">The yearly change removed.</param>
public sealed record LineYearlyChangeRemovedEvent(BudgetId BudgetId, LineId LineId, YearlyChangeId YearlyChangeId)
    : IDomainEvent;
