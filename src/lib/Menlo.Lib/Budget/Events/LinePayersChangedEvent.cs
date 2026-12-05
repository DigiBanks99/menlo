using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when who pays for a line changes from a month onwards.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="LineId">The line whose payers changed.</param>
/// <param name="FromMonth">The month, from 1 to 12, the new split starts in.</param>
public sealed record LinePayersChangedEvent(BudgetId BudgetId, LineId LineId, int FromMonth) : IDomainEvent;
