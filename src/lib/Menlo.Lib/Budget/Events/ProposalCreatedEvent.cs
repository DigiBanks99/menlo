using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a proposal is created in a budget.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="ProposalId">The proposal created.</param>
public sealed record ProposalCreatedEvent(BudgetId BudgetId, ProposalId ProposalId) : IDomainEvent;
