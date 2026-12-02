using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a change is taken out of a proposal.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="ProposalId">The proposal.</param>
/// <param name="ProposalChangeId">The change.</param>
public sealed record ProposalChangeTakenOutEvent(BudgetId BudgetId, ProposalId ProposalId, ProposalChangeId ProposalChangeId) : IDomainEvent;
