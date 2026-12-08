using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a proposal is dismissed: deleted from the budget with everything in it.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="ProposalId">The proposal dismissed.</param>
public sealed record ProposalDismissedEvent(BudgetId BudgetId, ProposalId ProposalId) : IDomainEvent;
