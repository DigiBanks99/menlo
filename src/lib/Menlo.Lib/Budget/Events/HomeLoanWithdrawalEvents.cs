using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a withdrawal is added to the home loan.
/// </summary>
/// <param name="BudgetId">The ID of the budget the home loan belongs to.</param>
/// <param name="WithdrawalId">The ID of the new withdrawal.</param>
public sealed record HomeLoanWithdrawalAddedEvent(BudgetId BudgetId, HomeLoanWithdrawalId WithdrawalId) : IDomainEvent;

/// <summary>
/// Domain event raised when a withdrawal is removed from the home loan.
/// </summary>
/// <param name="BudgetId">The ID of the budget the home loan belongs to.</param>
/// <param name="WithdrawalId">The ID the withdrawal had.</param>
public sealed record HomeLoanWithdrawalRemovedEvent(BudgetId BudgetId, HomeLoanWithdrawalId WithdrawalId) : IDomainEvent;
