using Menlo.AI.Interfaces;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Receipts;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.Enums;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Menlo.Api.Receipts;

/// <summary>
/// How often the reading worker looks for work, bound from <c>Menlo:Receipts:Reading</c>.
/// </summary>
public sealed class ReceiptReadingOptions
{
    public const string SectionName = "Menlo:Receipts:Reading";

    /// <summary>How long the worker waits before looking again when no receipt is waiting.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long the worker waits before trying again when the model is down or something unexpected failed.</summary>
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Reads receipts in the background, one at a time, oldest first: reading is never part of the upload, because a read
/// takes minutes. It only runs while <c>Features:Budget</c> is on, like the receipt endpoints.
/// </summary>
/// <remarks>
/// <para>
/// Menlo runs as one process, so a receipt left in Reading when the worker starts is one an earlier run was reading
/// when it stopped. The worker puts those back to Waiting first, without counting an attempt.
/// </para>
/// <para>
/// A receipt moves to Reading once the read is through the model gate, so Reading never shows while it is really
/// waiting behind another model call. When the model can't be reached the receipt goes back to Waiting and the worker
/// tries again after <see cref="ReceiptReadingOptions.RetryInterval"/>. A read that runs out of time goes back to
/// Waiting once, and ends in Couldn't read the second time. A receipt a member discards while it is being read is let go.
/// </para>
/// </remarks>
public sealed class ReceiptReadingWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IOptions<ReceiptReadingOptions> options,
    TimeProvider timeProvider,
    ReceiptEvents events,
    ILogger<ReceiptReadingWorker> logger) : BackgroundService
{
    private enum Outcome
    {
        /// <summary>No receipt was waiting.</summary>
        NothingToRead,

        /// <summary>A receipt was taken and has been dealt with; look for the next straight away.</summary>
        Done,

        /// <summary>The model couldn't be reached, or something unexpected failed; wait before trying again.</summary>
        TryAgainLater
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ReceiptReadingOptions settings = options.Value;
        bool recovered = false;

        while (!stoppingToken.IsCancellationRequested)
        {
            Outcome outcome = Outcome.NothingToRead;
            try
            {
                if (configuration.GetValue(PageContext.BudgetFeatureFlag, defaultValue: false))
                {
                    if (!recovered)
                    {
                        await ReturnInterruptedReadsToWaitingAsync(stoppingToken);
                        recovered = true;
                    }

                    outcome = await ReadOldestAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.ReadingReceiptsFailed(ex, settings.RetryInterval);
                outcome = Outcome.TryAgainLater;
            }

            TimeSpan wait = outcome switch
            {
                Outcome.Done => TimeSpan.Zero,
                Outcome.TryAgainLater => settings.RetryInterval,
                _ => settings.PollInterval
            };

            try
            {
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, timeProvider, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ReturnInterruptedReadsToWaitingAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IReceiptContext receipts = scope.ServiceProvider.GetRequiredService<IReceiptContext>();

        List<Receipt> interrupted = await receipts.Receipts
            .Where(r => r.Status == ReceiptStatus.Reading)
            .ToListAsync(cancellationToken);
        if (interrupted.Count == 0)
        {
            return;
        }

        foreach (Receipt receipt in interrupted)
        {
            receipt.ReturnToWaiting();
        }

        await TrySaveAsync(receipts, cancellationToken);
        events.Changed();
        logger.ReceiptsPutBackToWaiting(interrupted.Count);
    }

    private async Task<Outcome> ReadOldestAsync(CancellationToken stoppingToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IReceiptContext receipts = scope.ServiceProvider.GetRequiredService<IReceiptContext>();
        IReceiptReader reader = scope.ServiceProvider.GetRequiredService<IReceiptReader>();

        Receipt? receipt = await receipts.Receipts
            .Include(r => r.Photos)
            .Where(r => r.Status == ReceiptStatus.Waiting)
            .OrderBy(r => r.TakenAt)
            .FirstOrDefaultAsync(stoppingToken);
        if (receipt is null)
        {
            return Outcome.NothingToRead;
        }

        List<byte[]> photos = [.. receipt.Photos.OrderBy(p => p.Position).Select(p => p.Jpeg)];
        bool reading = false;

        try
        {
            ReceiptReading read = await reader.ReadAsync(
                photos,
                async cancellationToken =>
                {
                    // The model is free: only now is the receipt being read
                    receipt.StartReading();
                    await receipts.SaveChangesAsync(cancellationToken);
                    reading = true;
                    events.Changed();
                },
                stoppingToken);

            // Still Reading: the receipt is only ready to check once its items have been placed (or left unsorted)
            ReceiptSplitProposer proposer = scope.ServiceProvider.GetRequiredService<ReceiptSplitProposer>();
            read = await proposer.ProposeAsync(receipt.Year, read, stoppingToken);

            receipt.Read(read);
            await receipts.SaveChangesAsync(stoppingToken);
            events.Changed();
            logger.ReceiptRead(receipt.Id.Value, receipt.Status);
            return Outcome.Done;
        }
        catch (DbUpdateConcurrencyException)
        {
            // A member discarded the receipt while it was being read
            logger.ReceiptDiscardedWhileRead(receipt.Id.Value);
            return Outcome.Done;
        }
        catch (TimeoutException) when (reading)
        {
            receipt.TimeOut();
            await TrySaveAsync(receipts, CancellationToken.None);
            events.Changed();
            logger.ReadingReceiptTimedOut(receipt.Id.Value, receipt.Attempts, receipt.Status);
            return Outcome.Done;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Menlo is stopping: leave the receipt Waiting for the next start rather than Reading
            if (reading)
            {
                receipt.ReturnToWaiting();
                await TrySaveAsync(receipts, CancellationToken.None);
                events.Changed();
            }

            throw;
        }
        catch (Exception ex)
        {
            // The model is down, or the call failed: the read doesn't count, and the receipt waits for the model
            logger.ReadingReceiptFailed(ex, receipt.Id.Value);
            if (reading)
            {
                receipt.ReturnToWaiting();
                await TrySaveAsync(receipts, CancellationToken.None);
                events.Changed();
            }

            return Outcome.TryAgainLater;
        }
    }

    private async Task TrySaveAsync(IReceiptContext receipts, CancellationToken cancellationToken)
    {
        try
        {
            await receipts.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.UnsavedReceiptDiscarded();
        }
    }
}

internal static partial class ReceiptReadingLog
{
    [LoggerMessage(LogLevel.Error, "Reading receipts failed. Trying again in {Interval}.")]
    public static partial void ReadingReceiptsFailed(this ILogger logger, Exception exception, TimeSpan interval);

    [LoggerMessage(LogLevel.Information, "Put {Count} receipts left in Reading back to Waiting.")]
    public static partial void ReceiptsPutBackToWaiting(this ILogger logger, int count);

    [LoggerMessage(LogLevel.Information, "Read receipt {ReceiptId}: {Status}.")]
    public static partial void ReceiptRead(this ILogger logger, Guid receiptId, ReceiptStatus status);

    [LoggerMessage(LogLevel.Information, "Receipt {ReceiptId} was discarded while it was being read.")]
    public static partial void ReceiptDiscardedWhileRead(this ILogger logger, Guid receiptId);

    [LoggerMessage(LogLevel.Warning, "Reading receipt {ReceiptId} ran out of time (attempt {Attempts}): {Status}.")]
    public static partial void ReadingReceiptTimedOut(this ILogger logger, Guid receiptId, int attempts, ReceiptStatus status);

    [LoggerMessage(LogLevel.Warning, "Reading receipt {ReceiptId} failed. Putting it back to Waiting.")]
    public static partial void ReadingReceiptFailed(this ILogger logger, Exception exception, Guid receiptId);

    [LoggerMessage(LogLevel.Information, "A receipt was discarded while it was being read.")]
    public static partial void UnsavedReceiptDiscarded(this ILogger logger);
}
