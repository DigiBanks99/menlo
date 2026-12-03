using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Budget.Events;

/// <summary>
/// Domain event raised when a proposal is committed: its changes are applied to the plan from the current month, as one
/// commit, and the proposal is deleted.
/// </summary>
/// <param name="BudgetId">The ID of the budget.</param>
/// <param name="ProposalId">The proposal committed.</param>
/// <param name="FromMonth">The current month, from 1 to 12, the changes apply from.</param>
/// <param name="LineIds">The lines the commit changed or added.</param>
public sealed record ProposalCommittedEvent(
    BudgetId BudgetId,
    ProposalId ProposalId,
    int FromMonth,
    IReadOnlyList<LineId> LineIds) : IDomainEvent;
