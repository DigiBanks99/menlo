using Menlo.Application.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Insights;

/// <summary>
/// An open suggestion of the agent's about a line.
/// </summary>
/// <param name="Line">The line.</param>
/// <param name="Suggestion">The suggestion.</param>
public sealed record LineSuggestion(LineId Line, ProposalId Suggestion);

/// <summary>
/// Reads which lines have an open suggestion.
/// </summary>
/// <param name="budgets">The budget slice of the database.</param>
public sealed class LineSuggestionsQuery(IBudgetContext budgets)
{
    /// <summary>
    /// Reads the open suggestions of a year's budget, the newest first. A dismissed or applied one is gone.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<IReadOnlyList<LineSuggestion>> OfYearAsync(int year, CancellationToken cancellationToken)
    {
        var found = await budgets.Budgets
            .AsNoTracking()
            .Where(budget => budget.Year == year)
            .SelectMany(budget => budget.Proposals)
            .Where(proposal => proposal.Trigger != null && proposal.SuggestedLineId != null)
            .OrderByDescending(proposal => proposal.AuditInfo.CreatedAt)
            .Select(proposal => new { proposal.Id, proposal.SuggestedLineId })
            .ToListAsync(cancellationToken);

        return [.. found.Select(proposal => new LineSuggestion(proposal.SuggestedLineId.GetValueOrDefault(), proposal.Id))];
    }
}
