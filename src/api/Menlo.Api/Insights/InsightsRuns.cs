using Menlo.Application.Insights;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Lib.Insights.Enums;
using Microsoft.Extensions.Options;

namespace Menlo.Api.Insights;

/// <summary>
/// Works out Insights in the background, one run at a time. Menlo runs as one process, so one in-process lock is all that
/// takes. A run is stopped when it takes longer than <see cref="InsightsOptions.RunTimeout"/>. Each year is kept as soon as
/// it is done, so a run that ends early leaves the last result of the years it didn't get to.
/// </summary>
public sealed class InsightsRuns(
    IServiceScopeFactory scopes,
    IOptions<InsightsOptions> options,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<InsightsRuns> logger)
{
    private readonly object _lock = new();
    private bool _isGoing;
    private Task _completion = Task.CompletedTask;

    /// <summary>
    /// Gets whether a run is going. It is until everything it kept can be read.
    /// </summary>
    public bool IsGoing
    {
        get
        {
            lock (_lock)
            {
                return _isGoing;
            }
        }
    }

    /// <summary>
    /// Starts working out a year, also when nothing in it changed, or joins the run that is going.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    public void StartOrJoin(int year) => TryStart(new Asked(year));

    /// <summary>
    /// Starts the run of a night when it is on and due, once a run that is going has ended. It never throws for something
    /// that went wrong here, because the budget agent's worker calls it.
    /// </summary>
    /// <param name="night">The day the night's work was due on.</param>
    /// <param name="cancellationToken">A token to stop waiting.</param>
    public async Task StartNightAsync(DateOnly night, CancellationToken cancellationToken)
    {
        try
        {
            if (!options.Value.Enabled || !await IsDueAsync(night, cancellationToken))
            {
                return;
            }

            while (!TryStart(new Night(night)))
            {
                await WhenIdleAsync().WaitAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.NightNotStarted(exception);
        }
    }

    /// <summary>
    /// Waits for the run that is going, if any.
    /// </summary>
    public Task WhenIdleAsync()
    {
        lock (_lock)
        {
            return _completion;
        }
    }

    private async Task<bool> IsDueAsync(DateOnly night, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        DateOnly? last = await scope.ServiceProvider.GetRequiredService<KeptInsights>().LastNightAsync(cancellationToken);
        return InsightsRun.IsDue(last, night, options.Value.EveryDays);
    }

    private bool TryStart(Reason reason)
    {
        lock (_lock)
        {
            if (_isGoing)
            {
                return false;
            }

            // The timeout starts here, not when the thread pool gets to the run, so it is measured from the start
            CancellationTokenSource timeout = new(options.Value.RunTimeout, time);
            DateTimeOffset startedAt = time.GetUtcNow();
            _isGoing = true;
            _completion = Task.Run(() => ExecuteAsync(reason, startedAt, timeout), CancellationToken.None);
            return true;
        }
    }

    private async Task ExecuteAsync(Reason reason, DateTimeOffset startedAt, CancellationTokenSource timeout)
    {
        using CancellationTokenSource timeoutScope = timeout;
        List<YearResult> done = [];
        InsightsRunOutcome outcome = InsightsRunOutcome.Completed;
        Exception? problem = null;
        try
        {
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, lifetime.ApplicationStopping);
            await WorkOutAsync(reason, done, linked.Token);
        }
        catch (Exception) when (timeout.IsCancellationRequested)
        {
            outcome = InsightsRunOutcome.TimedOut;
        }
        catch (Exception exception)
        {
            outcome = InsightsRunOutcome.Failed;
            problem = exception;
        }

        DateTimeOffset endedAt = time.GetUtcNow();
        logger.RunEnded(
            outcome == InsightsRunOutcome.Completed ? LogLevel.Information : LogLevel.Error,
            problem,
            outcome,
            endedAt - startedAt,
            done.Count,
            done.Sum(result => result.Stories.Count));
        await RecordAsync(reason, startedAt, endedAt, outcome, [.. done.Select(result => result.Verdict.Year)]);

        lock (_lock)
        {
            _isGoing = false;
        }
    }

    private async Task WorkOutAsync(Reason reason, List<YearResult> done, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        KeptInsights kept = scope.ServiceProvider.GetRequiredService<KeptInsights>();
        KeptTexts keptTexts = scope.ServiceProvider.GetRequiredService<KeptTexts>();
        StoryTexts texts = scope.ServiceProvider.GetRequiredService<StoryTexts>();
        IInflationRates inflation = scope.ServiceProvider.GetRequiredService<IInflationRates>();

        HouseholdHistory history = await scope.ServiceProvider.GetRequiredService<HouseholdHistoryQuery>().ReadAsync(cancellationToken);
        IReadOnlyDictionary<int, YearInsights> before = await kept.AllAsync(cancellationToken);
        IEnumerable<HistoryYear> years = reason switch
        {
            Asked asked => history.CoveredYears.Where(year => year.Year == asked.Year),
            Night => history.CoveredYears.OrderByDescending(year => year.Year == history.CurrentMonth.Year).ThenByDescending(year => year.Year)
        };

        try
        {
            foreach (HistoryYear year in years)
            {
                cancellationToken.ThrowIfCancellationRequested();

                Inflation? counts = await inflation.OnAsync(history.LastCoveredDay(year.Year), cancellationToken);
                string fingerprint = YearFingerprint.Of(history, counts, year.Year, texts.Author);
                before.TryGetValue(year.Year, out YearInsights? last);
                if (reason is Night && last is not null && !last.IsOutdated(fingerprint))
                {
                    continue;
                }

                // What is kept without all of the model's texts has the fingerprint of simple sentences, so the next night finds it outdated
                YearResult result = YearResult.Of(history, year, counts);
                string simple = YearFingerprint.Of(history, counts, year.Year);
                WrittenYear written;
                try
                {
                    written = await texts.WriteAsync(history, result, cancellationToken);
                }
                catch (Exception) when (cancellationToken.IsCancellationRequested && last?.Result is null)
                {
                    await kept.KeepAsync(result, simple, time.GetUtcNow(), CancellationToken.None);
                    throw;
                }

                await kept.KeepAsync(written.Result, written.IsComplete ? fingerprint : simple, time.GetUtcNow(), cancellationToken);
                done.Add(written.Result);
            }

            await keptTexts.CleanUpAsync(time.GetUtcNow(), cancellationToken);
        }
        finally
        {
            texts.LogCounts();
        }
    }

    // In a scope of its own, because the run's may still hold what couldn't be saved
    private async Task RecordAsync(Reason reason, DateTimeOffset startedAt, DateTimeOffset endedAt, InsightsRunOutcome outcome, IReadOnlyList<int> years)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<KeptInsights>().RecordAsync(
                reason switch
                {
                    Asked asked => InsightsRun.Asked(asked.Year, startedAt, endedAt, outcome, years),
                    Night night => InsightsRun.OfNight(night.Day, startedAt, endedAt, outcome, years)
                },
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.RunNotRecorded(exception);
        }
    }

    private sealed record Asked(int Year);

    private sealed record Night(DateOnly Day);

    private union Reason(Asked, Night);
}

internal static partial class InsightsRunsLog
{
    [LoggerMessage("The Insights run ended as {Outcome} after {Elapsed}, with {Years} years and {Stories} stories worked out.")]
    public static partial void RunEnded(
        this ILogger logger,
        LogLevel level,
        Exception? exception,
        InsightsRunOutcome outcome,
        TimeSpan elapsed,
        int years,
        int stories);

    [LoggerMessage(LogLevel.Error, "The Insights run could not be recorded.")]
    public static partial void RunNotRecorded(this ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Starting the night's Insights run failed.")]
    public static partial void NightNotStarted(this ILogger logger, Exception exception);
}
