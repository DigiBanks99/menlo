using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Menlo.Api.Receipts;

/// <summary>
/// Tells the open pages that receipts changed. Whatever changes a receipt (sending, reading, discarding) calls
/// <see cref="Changed"/>; each open server-sent events connection is a subscriber and sends its page the current state.
/// </summary>
/// <remarks>
/// Menlo runs as one process, so this is in memory. A signal says only that something changed: a subscriber that has not
/// caught up yet is told once, not once per change.
/// </remarks>
public sealed class ReceiptEvents
{
    private readonly ConcurrentDictionary<Guid, Channel<bool>> _subscribers = new();

    /// <summary>Tells every subscriber that a receipt was sent, changed status or was discarded.</summary>
    public void Changed()
    {
        foreach (Channel<bool> subscriber in _subscribers.Values)
        {
            subscriber.Writer.TryWrite(true);
        }
    }

    /// <summary>
    /// Starts listening. Dispose the subscription to stop.
    /// </summary>
    public ReceiptSubscription Subscribe()
    {
        Guid id = Guid.NewGuid();
        Channel<bool> channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true
        });
        _subscribers[id] = channel;

        return new ReceiptSubscription(channel.Reader, () => _subscribers.TryRemove(id, out _));
    }
}

/// <summary>
/// One listener for <see cref="ReceiptEvents"/>.
/// </summary>
public sealed class ReceiptSubscription(ChannelReader<bool> signals, Action unsubscribe) : IDisposable
{
    /// <summary>Waits for the next change, or for <paramref name="timeout"/> to pass, and says which happened.</summary>
    /// <returns>True when receipts changed; false when the time passed with no change.</returns>
    public async Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);

        try
        {
            await signals.ReadAsync(timer.Token);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public void Dispose() => unsubscribe();
}
