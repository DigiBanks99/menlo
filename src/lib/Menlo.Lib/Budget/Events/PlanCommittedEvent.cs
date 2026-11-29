using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when monthly amounts are committed to a budget's lines.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="FromMonth">The month, from 1 to 12, the amounts start in.</param>
/// <param name="LineIds">The lines whose amounts were committed.</param>
public sealed record PlanCommittedEvent(BudgetId BudgetId, int FromMonth, IReadOnlyList<LineId> LineIds) : IDomainEvent;
