using CSharpFunctionalExtensions;
using Menlo.AI.Interfaces;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;

namespace Menlo.Api.Budget;

/// <summary>
/// What a run did.
/// </summary>
/// <param name="Created">How many suggestions it made.</param>
/// <param name="Replaced">How many of its own it replaced.</param>
public sealed record AgentRunSummary(int Created, int Replaced);

/// <summary>
/// The work of one run, apart from starting and timing it, so the work can be replaced in a test.
/// </summary>
public interface IAgentRunner
{
    /// <summary>
    /// Judges a year and writes the agent's suggestions.
    /// </summary>
    Task<AgentRunSummary> RunAsync(int year, CancellationToken cancellationToken);
}

/// <summary>
/// The run: the home loan planned again for the months that passed, then the rules pass and the follow suggestions it leads
/// to, which need no model, then the analysis agent and the
/// proposal agent, which do, and the suggestions their checked candidates are published as. They can't fail the run: with
/// the model down, or when a pass fails or times out, the follow suggestions are already written and the year's problems
/// are queued for the next run, which takes them off once its passes finish.
/// </summary>
public sealed class FollowAgentRunner(IServiceScopeFactory scopes, BudgetAgentQueue queue, ILogger<FollowAgentRunner> logger) : IAgentRunner
{
    public async Task<AgentRunSummary> RunAsync(int year, CancellationToken cancellationToken)
    {
        await PlanHomeLoanAsync(year, cancellationToken);

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        BudgetProposalHandlers handlers = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();

        Result<IReadOnlyList<SuggestionResultDto>, BudgetError> followed = await handlers.FollowAsync(year, cancellationToken);
        if (followed.IsFailure)
        {
            throw new InvalidOperationException($"The run for {year} was refused: {followed.Error}");
        }

        IReadOnlyList<SuggestionResultDto> proposed = await ProposeSafelyAsync(scope.ServiceProvider, year, cancellationToken);
        IEnumerable<SuggestionResultDto> results = followed.Value.Concat(proposed);

        return new AgentRunSummary(
            results.Count(r => r.Outcome == SuggestionOutcome.Created),
            results.Count(r => r.Outcome == SuggestionOutcome.Replaced));
    }

    // The run judges the plan, so the plan is brought up to date first. When that fails, such as because a member saves the
    // budget at the same time, the next run does it
    private async Task PlanHomeLoanAsync(int year, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<HomeLoanPlanner>().PlanAgainAsync(year, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.HomeLoanNotPlanned(ex, year);
        }
    }

    /// <summary>
    /// The model passes, which can't fail the run: whatever goes wrong in them is logged, the problems are queued and the
    /// follow suggestions, already written, stay. The run being stopped, by its timeout or the app shutting down, ends them
    /// early; a run that timed out queues the problems too.
    /// </summary>
    private async Task<IReadOnlyList<SuggestionResultDto>> ProposeSafelyAsync(IServiceProvider services, int year, CancellationToken cancellationToken)
    {
        try
        {
            return await ProposeAsync(services, year, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Stopped by the run's timeout (or the app stopping): the token is spent, so the problems are read without it
            await QueueAsync(services, year, ModelPassFailure.TimedOut);
            throw;
        }
        catch (Exception ex)
        {
            logger.ModelPassesFailed(ex, year);
            await QueueAsync(services, year, ModelPassFailure.Unavailable);
            return [];
        }
    }

    private async Task<IReadOnlyList<SuggestionResultDto>> ProposeAsync(IServiceProvider services, int year, CancellationToken cancellationToken)
    {
        if (!await services.GetRequiredService<IModelProbe>().IsAvailableAsync(cancellationToken))
        {
            logger.AnalysisLeftForAnotherRun(year);
            await QueueAsync(services, year, ModelPassFailure.Unavailable);
            return [];
        }

        Result<IReadOnlyList<CheckedCandidate>, BudgetError> proposed =
            await services.GetRequiredService<YearProposalHandlers>().ProposeAsync(year, cancellationToken);
        if (proposed.IsFailure)
        {
            logger.AnalysisGaveNothing(year, proposed.Error.Message);
            if (proposed.Error is ModelPassError failed)
            {
                await QueueAsync(services, year, failed.Failure);
            }

            return [];
        }

        // The passes finished, so nothing waits for the model any more, whatever the publishing comes to
        queue.Clear(year);

        Result<IReadOnlyList<SuggestionResultDto>, BudgetError> published =
            await services.GetRequiredService<BudgetProposalHandlers>().PublishAsync(year, proposed.Value, cancellationToken);
        if (published.IsFailure)
        {
            logger.SuggestionsNotPublished(year, published.Error.Message);
            return [];
        }

        return published.Value;
    }

    /// <summary>
    /// Puts the year's problems on the queue. Reading them is rules only, and if it fails the queue is left as it was.
    /// </summary>
    private async Task QueueAsync(IServiceProvider services, int year, ModelPassFailure reason)
    {
        try
        {
            Result<IReadOnlyList<QueuedProblem>, BudgetError> problems =
                await services.GetRequiredService<YearProposalHandlers>().ReadProblemsAsync(year, CancellationToken.None);
            if (problems.IsSuccess)
            {
                queue.Queue(year, problems.Value, reason);
                logger.ProblemsWaitForNextRun(problems.Value.Count, year, reason);
            }
        }
        catch (Exception ex)
        {
            logger.ProblemsNotQueued(ex, year);
        }
    }
}

/// <summary>
/// Starts and tracks the agent's runs. Menlo runs as one process, so one in-process lock is all it takes for a year to
/// have one run at a time: starting a run while one is going joins it. A run is stopped when it takes longer than
/// <see cref="BudgetAgentOptions.RunTimeout"/>, and nothing makes up for a run that was missed.
/// </summary>
public sealed class BudgetAgent(
    IAgentRunner runner,
    Microsoft.Extensions.Options.IOptions<BudgetAgentOptions> options,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<BudgetAgent> logger)
{
    private readonly object _lock = new();
    private readonly Dictionary<int, RunState> _latest = [];

    /// <summary>
    /// Starts a run for a year, or joins the one that is going.
    /// </summary>
    /// <param name="year">The budget year.</param>
    /// <returns>The run, which is still going when it starts.</returns>
    public AgentRunDto StartOrJoin(int year)
    {
        lock (_lock)
        {
            if (_latest.TryGetValue(year, out RunState? current) && current.Outcome == AgentRunOutcome.Running)
            {
                return current.ToDto();
            }

            RunState state = new(year, time.GetUtcNow());
            _latest[year] = state;

            // The timeout starts here, not when the thread pool gets to the run, so it is measured from the start
            CancellationTokenSource timeout = new(options.Value.RunTimeout, time);
            state.Completion = Task.Run(() => ExecuteAsync(state, timeout));

            return state.ToDto();
        }
    }

    /// <summary>
    /// Gets the latest run for a year since the app started.
    /// </summary>
    /// <param name="year">The budget year.</param>
    /// <returns>The run, or <see langword="null"/> when there has been none.</returns>
    public AgentRunDto? LastRun(int year)
    {
        lock (_lock)
        {
            return _latest.TryGetValue(year, out RunState? state) ? state.ToDto() : null;
        }
    }

    /// <summary>
    /// Waits for the run for a year that is going, if any.
    /// </summary>
    /// <param name="year">The budget year.</param>
    public Task WhenIdleAsync(int year)
    {
        lock (_lock)
        {
            return _latest.TryGetValue(year, out RunState? state) ? state.Completion ?? Task.CompletedTask : Task.CompletedTask;
        }
    }

    private async Task ExecuteAsync(RunState state, CancellationTokenSource timeout)
    {
        using CancellationTokenSource timeoutScope = timeout;
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, lifetime.ApplicationStopping);
        AgentRunOutcome outcome;
        AgentRunSummary summary = new(0, 0);
        try
        {
            summary = await runner.RunAsync(state.Year, linked.Token);
            outcome = AgentRunOutcome.Completed;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            logger.RunTimedOut(state.Year, options.Value.RunTimeout);
            outcome = AgentRunOutcome.TimedOut;
        }
        catch (Exception ex)
        {
            logger.RunFailed(ex, state.Year);
            outcome = AgentRunOutcome.Failed;
        }

        lock (_lock)
        {
            state.Finish(outcome, summary, time.GetUtcNow());
        }
    }

    private sealed class RunState(int year, DateTimeOffset startedAt)
    {
        public int Year { get; } = year;

        public DateTimeOffset StartedAt { get; } = startedAt;

        public DateTimeOffset? FinishedAt { get; private set; }

        public AgentRunOutcome Outcome { get; private set; } = AgentRunOutcome.Running;

        public AgentRunSummary Summary { get; private set; } = new(0, 0);

        public Task? Completion { get; set; }

        public void Finish(AgentRunOutcome outcome, AgentRunSummary summary, DateTimeOffset at)
        {
            Outcome = outcome;
            Summary = summary;
            FinishedAt = at;
        }

        public AgentRunDto ToDto() => new(Year, StartedAt, FinishedAt, Outcome, Summary.Created, Summary.Replaced);
    }
}

internal static partial class BudgetAgentLog
{
    [LoggerMessage(LogLevel.Warning, "The home loan of {Year} could not be planned again; the next run tries it again.")]
    public static partial void HomeLoanNotPlanned(this ILogger logger, Exception exception, int year);

    [LoggerMessage(LogLevel.Warning, "The model passes for {Year} failed; the follow suggestions stay.")]
    public static partial void ModelPassesFailed(this ILogger logger, Exception exception, int year);

    [LoggerMessage(LogLevel.Information, "The model is unavailable, so the analysis for {Year} was left for another run.")]
    public static partial void AnalysisLeftForAnotherRun(this ILogger logger, int year);

    [LoggerMessage(LogLevel.Warning, "The analysis and proposals for {Year} gave nothing: {Error}")]
    public static partial void AnalysisGaveNothing(this ILogger logger, int year, string error);

    [LoggerMessage(LogLevel.Warning, "The suggestions for {Year} weren't published: {Error}")]
    public static partial void SuggestionsNotPublished(this ILogger logger, int year, string error);

    [LoggerMessage(LogLevel.Information, "{Count} problems for {Year} wait for the next run: {Reason}.")]
    public static partial void ProblemsWaitForNextRun(this ILogger logger, int count, int year, ModelPassFailure reason);

    [LoggerMessage(LogLevel.Warning, "The problems for {Year} could not be queued.")]
    public static partial void ProblemsNotQueued(this ILogger logger, Exception exception, int year);

    [LoggerMessage(LogLevel.Warning, "The agent's run for {Year} took longer than {Timeout} and was stopped.")]
    public static partial void RunTimedOut(this ILogger logger, int year, TimeSpan timeout);

    [LoggerMessage(LogLevel.Error, "The agent's run for {Year} failed.")]
    public static partial void RunFailed(this ILogger logger, Exception exception, int year);
}
