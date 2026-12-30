using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when the home loan is removed from a budget. Its lines stay.
/// </summary>
/// <param name="BudgetId">The ID of the budget the home loan belonged to.</param>
/// <param name="HomeLoanId">The ID of the removed home loan.</param>
public sealed record HomeLoanRemovedEvent(BudgetId BudgetId, HomeLoanId HomeLoanId) : IDomainEvent;
