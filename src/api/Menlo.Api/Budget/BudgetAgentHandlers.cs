using CSharpFunctionalExtensions;
using Menlo.AI.Configuration;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// Whether the model server answers.
/// </summary>
public interface IModelProbe
{
    /// <summary>
    /// Asks the model server whether it is there.
    /// </summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Asks llama-server for its models, with a short patience.
/// </summary>
public sealed class ModelProbe(IHttpClientFactory httpClients, IOptions<AiSettings> settings) : IModelProbe
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        if (settings.Value.Endpoint is not { } endpoint)
        {
            return false;
        }

        using CancellationTokenSource patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        try
        {
            using HttpClient client = httpClients.CreateClient(nameof(ModelProbe));
            using HttpResponseMessage response = await client.GetAsync(
                new Uri($"{endpoint.AbsoluteUri.TrimEnd('/')}/models"),
                patience.Token);

            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>
/// What can be done with the budget agent: start a run and read how it stands. The JSON endpoints call these, and so
/// will the budget page.
/// </summary>
public sealed class BudgetAgentHandlers(IBudgetContext context, BudgetAgent agent, IModelProbe model, BudgetAgentQueue queue)
{
    /// <summary>
    /// Starts a run for a year, or joins the one that is going. It answers at once; the run goes on in the background.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The run, or why it is refused: the year has no budget.</returns>
    public async Task<Result<AgentRunDto, BudgetError>> StartRunAsync(int year, CancellationToken cancellationToken)
    {
        if (!await context.Budgets.AnyAsync(b => b.Year == year, cancellationToken))
        {
            return new BudgetNotFoundError(year);
        }

        return agent.StartOrJoin(year);
    }

    /// <summary>
    /// Counts the suggestions of the agent that are open in a year. It doesn't ask the model server, so it is cheap
    /// enough for every page.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>How many are open; none when the year has no budget.</returns>
    public async Task<int> OpenSuggestionsAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, cancellationToken);

        return budget?.Proposals.Count(p => p.IsSuggestion) ?? 0;
    }

    /// <summary>
    /// Reads how the agent stands for a year.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The status, or why it is refused: the year has no budget.</returns>
    public async Task<Result<AgentStatusDto, BudgetError>> StatusAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        AgentRunDto? last = agent.LastRun(year);

        return new AgentStatusDto(
            last?.Outcome == AgentRunOutcome.Running,
            last,
            await model.IsAvailableAsync(cancellationToken),
            budget.Proposals.Count(p => p.IsSuggestion),
            queue.For(year));
    }
}
