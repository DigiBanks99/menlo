using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a proposal is renamed.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="ProposalId">The proposal renamed.</param>
public sealed record ProposalRenamedEvent(BudgetId BudgetId, ProposalId ProposalId) : IDomainEvent;
