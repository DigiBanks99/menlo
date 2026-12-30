using Menlo.Api.Ui.Shared;
using Menlo.Application.Purchases;
using System.Threading.Channels;

namespace Menlo.Api.Purchases;

/// <summary>
/// Tells the matching worker that there may be something to match. Menlo runs as one process, so this is in memory. Asking
/// again before the worker got to it is the same as asking once.
/// </summary>
public sealed class ItemMatchingSignal
{
    private readonly Channel<bool> _asked = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Asks for the unsorted items to be matched.</summary>
    public void Ask() => _asked.Writer.TryWrite(true);

    /// <summary>Waits until someone asks.</summary>
    /// <param name="cancellationToken">A token to stop waiting.</param>
    public async Task WaitAsync(CancellationToken cancellationToken) => await _asked.Reader.ReadAsync(cancellationToken);
}

/// <summary>
/// Gives unsorted items whose text is known at their shop its product, in the background, so saving a receipt never waits
/// for it. It runs when Menlo starts, and each time <see cref="ItemMatchingSignal"/> asks for it. It does nothing while
/// <c>Features:Budget</c> is off.
/// </summary>
public sealed class ItemMatchingWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ItemMatchingSignal signal,
    TimeProvider timeProvider,
    ILogger<ItemMatchingWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                if (await MatchAsync(stoppingToken))
                {
                    await signal.WaitAsync(stoppingToken);
                }
                else
                {
                    await Task.Delay(RetryInterval, timeProvider, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Menlo is stopping, and what isn't matched yet is matched when it starts
        }
    }

    // Whether it worked
    private async Task<bool> MatchAsync(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>(PageContext.BudgetFeatureFlag))
        {
            return true;
        }

        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            int matched = await scope.ServiceProvider.GetRequiredService<ItemSorting>().MatchKnownAsync(cancellationToken);
            if (matched > 0)
            {
                logger.ItemsMatched(matched);
            }

            return true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.MatchingItemsFailed(exception, RetryInterval);
            return false;
        }
    }
}

internal static partial class ItemMatchingLog
{
    [LoggerMessage(LogLevel.Information, "Matched {Count} purchased items to products by their text.")]
    public static partial void ItemsMatched(this ILogger logger, int count);

    [LoggerMessage(LogLevel.Error, "Matching purchased items failed. Trying again in {Interval}.")]
    public static partial void MatchingItemsFailed(this ILogger logger, Exception exception, TimeSpan interval);
}
