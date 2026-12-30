using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when the home loan is set up in a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget the home loan belongs to.</param>
/// <param name="HomeLoanId">The ID of the new home loan.</param>
public sealed record HomeLoanSetUpEvent(BudgetId BudgetId, HomeLoanId HomeLoanId) : IDomainEvent;
