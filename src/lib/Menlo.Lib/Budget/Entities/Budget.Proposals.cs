using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's proposals: named sets of uncommitted changes, kept apart from the plan.
/// </summary>
public sealed partial class Budget
{
    private readonly List<Proposal> _proposals = [];

    /// <summary>
    /// Gets the budget's proposals.
    /// </summary>
    public IReadOnlyCollection<Proposal> Proposals => _proposals.AsReadOnly();

    /// <summary>
    /// Creates a proposal. Names don't have to be unique.
    /// </summary>
    /// <param name="name">The proposal's name. Spaces around it are trimmed.</param>
    /// <returns>The new proposal, or why it can't be created: its name is blank or too long.</returns>
    public Result<Proposal, BudgetError> CreateProposal(string? name)
    {
        string? trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > Proposal.MaxNameLength)
        {
            return new InvalidProposalNameError(name);
        }

        Proposal proposal = Proposal.Create(Id, trimmed);
        _proposals.Add(proposal);
        AddDomainEvent(new ProposalCreatedEvent(Id, proposal.Id));

        return proposal;
    }

    /// <summary>
    /// Renames a proposal. Its ID and everything in it stay.
    /// </summary>
    /// <param name="proposalId">The proposal to rename.</param>
    /// <param name="name">The new name. Spaces around it are trimmed.</param>
    /// <returns>The renamed proposal, or why it can't be renamed: the budget has no such proposal, or the name is blank
    /// or too long.</returns>
    public Result<Proposal, BudgetError> RenameProposal(ProposalId proposalId, string? name)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        string? trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > Proposal.MaxNameLength)
        {
            return new InvalidProposalNameError(name);
        }

        if (trimmed != proposal.Name)
        {
            proposal.Rename(trimmed);
            AddDomainEvent(new ProposalRenamedEvent(Id, proposalId));
        }

        return proposal;
    }

    /// <summary>
    /// Dismisses a proposal: it is deleted, with everything in it, and the plan is untouched.
    /// </summary>
    /// <param name="proposalId">The proposal to dismiss.</param>
    /// <returns>Nothing on success, or why it can't be dismissed: the budget has no such proposal.</returns>
    public UnitResult<BudgetError> DismissProposal(ProposalId proposalId)
    {
        Proposal? proposal = _proposals.Find(p => p.Id == proposalId);
        if (proposal is null)
        {
            return new ProposalNotFoundError(proposalId);
        }

        // A member's dismiss is remembered, so the agent doesn't make the suggestion again until the line is doing worse
        if (proposal.IsSuggestion)
        {
            RememberDismissed(proposal);
        }

        _proposals.Remove(proposal);
        AddDomainEvent(new ProposalDismissedEvent(Id, proposalId));

        return UnitResult.Success<BudgetError>();
    }
}
