using Menlo.AI.Interfaces;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Entities;
using Microsoft.Extensions.Options;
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

    /// <summary>Waits until someone asks, or for a while.</summary>
    /// <param name="atMost">How long to wait at most.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">A token to stop waiting.</param>
    public async Task WaitAsync(TimeSpan atMost, TimeProvider time, CancellationToken cancellationToken)
    {
        using CancellationTokenSource patience = new(atMost, time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(patience.Token, cancellationToken);
        try
        {
            await WaitAsync(either.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // It waited long enough
        }
    }
}

/// <summary>
/// Gives unsorted items their product in the background, so saving a receipt never waits for it: first the items whose text is
/// known at their shop, and then, with an embedding model, those that both searches put the same product first for. It runs
/// when Menlo starts, and each time <see cref="ItemMatchingSignal"/> asks for it. It does nothing while
/// <c>Features:Budget</c> is off.
/// </summary>
public sealed class ItemMatchingWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IOptions<ItemMatchingOptions> options,
    MeaningSearch meaning,
    ItemMatchingSignal signal,
    TimeProvider timeProvider,
    ILogger<ItemMatchingWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ModelRetryInterval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                if (await MatchAsync(stoppingToken) is { } retry)
                {
                    await signal.WaitAsync(retry, timeProvider, stoppingToken);
                }
                else
                {
                    await signal.WaitAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Menlo is stopping, and what isn't matched yet is matched when it starts
        }
    }

    // When to try again, or null when it worked
    private async Task<TimeSpan?> MatchAsync(CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>(PageContext.BudgetFeatureFlag))
        {
            return null;
        }

        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            int matched = await scope.ServiceProvider.GetRequiredService<ItemSorting>().MatchKnownAsync(cancellationToken);
            if (matched > 0)
            {
                logger.ItemsMatched(matched);
            }

            return await SearchAsync(scope.ServiceProvider, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.MatchingItemsFailed(exception, RetryInterval);
            return RetryInterval;
        }
    }

    private async Task<TimeSpan?> SearchAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        IEmbedder embedder = services.GetRequiredService<IEmbedder>();
        if (embedder.Model is not { } model)
        {
            return null;
        }

        SearchMatching matching = services.GetRequiredService<SearchMatching>();
        IReadOnlyList<string> missing = await matching.PrepareAsync(MatchingRun.With(model, options.Value.MinSpellingScore), cancellationToken);
        foreach (string[] texts in missing.Chunk(IEmbedder.MaxTexts))
        {
            IReadOnlyList<TextVector> vectors;
            try
            {
                vectors = await embedder.EmbedAsync(texts, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                meaning.Pause();
                logger.EmbeddingModelAway(exception, ModelRetryInterval);
                return ModelRetryInterval;
            }

            await matching.KeepAsync(vectors, cancellationToken);
        }

        int changed = await matching.MatchAsync(cancellationToken);
        if (changed > 0)
        {
            logger.ItemsSearched(changed);
        }

        return null;
    }
}

internal static partial class ItemMatchingLog
{
    [LoggerMessage(LogLevel.Information, "Matched {Count} purchased items to products by their text.")]
    public static partial void ItemsMatched(this ILogger logger, int count);

    [LoggerMessage(LogLevel.Information, "Matched, changed or unsorted {Count} purchased items by the searches.")]
    public static partial void ItemsSearched(this ILogger logger, int count);

    [LoggerMessage(LogLevel.Warning, "The embedding model could not compare purchased items. Trying again in {Interval}, or when there is something new.")]
    public static partial void EmbeddingModelAway(this ILogger logger, Exception exception, TimeSpan interval);

    [LoggerMessage(LogLevel.Error, "Matching purchased items failed. Trying again in {Interval}, or when there is something new.")]
    public static partial void MatchingItemsFailed(this ILogger logger, Exception exception, TimeSpan interval);
}
