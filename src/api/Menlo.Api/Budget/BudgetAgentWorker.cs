using CSharpFunctionalExtensions;
using Menlo.Api.Insights;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Microsoft.Extensions.Options;

namespace Menlo.Api.Budget;

/// <summary>
/// Starts the agent once a night, at <see cref="BudgetAgentOptions.NightlyAt"/> local time, for the current year. There
/// is no catch-up: a night the app was down for, or woke too late for, is missed. It only runs while
/// <c>Features:Budget</c> is on, and checks the flag at the time. Once the agent's run has ended, however it ended, it starts
/// the night's run of Insights, so that the two never compete for the model.
/// </summary>
public sealed class BudgetAgentWorker(
    IServiceScopeFactory scopes,
    BudgetAgent agent,
    InsightsRuns insights,
    IConfiguration configuration,
    IOptions<BudgetAgentOptions> options,
    TimeProvider time,
    ILogger<BudgetAgentWorker> logger) : BackgroundService
{
    /// <summary>
    /// Finds the next time of day after a moment, in the household's time zone.
    /// </summary>
    /// <param name="now">The present moment.</param>
    /// <param name="at">The local time of day.</param>
    /// <returns>The moment, which is always after <paramref name="now"/>.</returns>
    public static DateTimeOffset NextRun(DateTimeOffset now, TimeOnly at)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(now, BudgetCalendar.Zone);
        DateTime next = local.Date + at.ToTimeSpan();
        if (next <= local.DateTime)
        {
            next = next.AddDays(1);
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(next, DateTimeKind.Unspecified), BudgetCalendar.Zone), TimeSpan.Zero);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        BudgetAgentOptions settings = options.Value;
        while (!stoppingToken.IsCancellationRequested)
        {
            DateTimeOffset due = NextRun(time.GetUtcNow(), settings.NightlyAt);
            try
            {
                await Task.Delay(due - time.GetUtcNow(), time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            DateTimeOffset now = time.GetUtcNow();
            if (now - due > settings.MissedAfter)
            {
                logger.NightlyRunMissed(due);
                continue;
            }

            if (!configuration.GetValue(PageContext.BudgetFeatureFlag, defaultValue: false))
            {
                continue;
            }

            int year = BudgetCalendar.CurrentMonth(now).Year;
            await StartAsync(year, stoppingToken);
            await agent.WhenIdleAsync(year).WaitAsync(stoppingToken);
            await insights.StartNightAsync(BudgetCalendar.Today(due), stoppingToken);
        }
    }

    private async Task StartAsync(int year, CancellationToken stoppingToken)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            BudgetAgentHandlers handlers = scope.ServiceProvider.GetRequiredService<BudgetAgentHandlers>();
            Result<AgentRunDto, BudgetError> started = await handlers.StartRunAsync(year, stoppingToken);
            if (started.IsFailure)
            {
                logger.NothingToRun(started.Error);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.NightlyRunNotStarted(ex);
        }
    }
}

internal static partial class BudgetAgentWorkerLog
{
    [LoggerMessage(LogLevel.Warning, "The agent's run due at {Due} was missed; it isn't made up for.")]
    public static partial void NightlyRunMissed(this ILogger logger, DateTimeOffset due);

    [LoggerMessage(LogLevel.Information, "The agent has nothing to run: {Error}")]
    public static partial void NothingToRun(this ILogger logger, BudgetError error);

    [LoggerMessage(LogLevel.Error, "Starting the agent's nightly run failed.")]
    public static partial void NightlyRunNotStarted(this ILogger logger, Exception exception);
}
