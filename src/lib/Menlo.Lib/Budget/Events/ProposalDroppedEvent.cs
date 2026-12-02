using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a proposal is dropped: deleted from the budget with everything in it.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="ProposalId">The proposal dropped.</param>
public sealed record ProposalDroppedEvent(BudgetId BudgetId, ProposalId ProposalId) : IDomainEvent;
