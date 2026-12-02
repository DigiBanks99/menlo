using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with a budget's proposals: create one, rename it, drop it, and list them. The JSON endpoints call
/// these, and so will the budget page.
/// </summary>
public sealed class BudgetProposalHandlers(IBudgetContext context)
{
    /// <summary>
    /// Creates a proposal.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The proposal's name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The new proposal, or why it is refused: the year has no budget, or the name is blank or too long.</returns>
    public async Task<Result<ProposalDto, BudgetError>> CreateAsync(
        int year,
        CreateProposalRequest request,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Proposal, BudgetError> created = budget.CreateProposal(request.Name);
        if (created.IsFailure)
        {
            return created.Error;
        }

        await context.SaveChangesAsync(cancellationToken);

        return ToDto(created.Value);
    }

    /// <summary>
    /// Renames a proposal.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="request">The new name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The renamed proposal, or why it is refused: the year has no budget or no such proposal, or the name is
    /// blank or too long.</returns>
    public async Task<Result<ProposalDto, BudgetError>> RenameAsync(
        int year,
        Guid proposalId,
        RenameProposalRequest request,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Proposal, BudgetError> renamed = budget.RenameProposal(new ProposalId(proposalId), request.Name);
        if (renamed.IsFailure)
        {
            return renamed.Error;
        }

        await context.SaveChangesAsync(cancellationToken);

        return ToDto(renamed.Value);
    }

    /// <summary>
    /// Drops a proposal: it is deleted, and the plan stays as it was.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Nothing on success, or why it is refused: the year has no budget or no such proposal.</returns>
    public async Task<UnitResult<BudgetError>> DropAsync(int year, Guid proposalId, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> dropped = budget.DropProposal(new ProposalId(proposalId));
        if (dropped.IsFailure)
        {
            return dropped.Error;
        }

        await context.SaveChangesAsync(cancellationToken);

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Lists a year's proposals.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The proposals by name, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<IReadOnlyList<ProposalDto>?> ListAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets
            .AsNoTracking()
            .SingleOrDefaultAsync(b => b.Year == year, cancellationToken);

        return budget?.Proposals
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id.Value)
            .Select(ToDto)
            .ToList();
    }

    private Task<BudgetAggregate?> FindAsync(int year, CancellationToken cancellationToken) =>
        context.Budgets.SingleOrDefaultAsync(b => b.Year == year, cancellationToken);

    private static ProposalDto ToDto(Proposal proposal) => new(proposal.Id.Value, proposal.Name);
}
