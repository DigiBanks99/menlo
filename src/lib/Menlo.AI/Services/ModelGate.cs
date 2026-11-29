using Menlo.AI.Interfaces;

namespace Menlo.AI.Services;

/// <summary>
/// A <see cref="SemaphoreSlim"/> of one: callers get the model in the order they arrive.
/// </summary>
internal sealed class ModelGate : IModelGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        return new Lease(_gate);
    }

    private sealed class Lease(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;

        // Releasing twice would let two calls through
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
