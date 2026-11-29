namespace Menlo.AI.Interfaces;

/// <summary>
/// The one in-process gate every model call in Menlo goes through, so only one call runs at a time. The shared
/// <c>llama-server</c> answers one request at a time: without the gate, a call's timeout would run while it waits
/// behind another call.
/// </summary>
/// <remarks>
/// <see cref="IChatService"/> and <see cref="IVisionService"/> enter the gate themselves. Code that calls a model
/// another way, such as a keyed chat client, enters it first and disposes the lease when its call is done. The gate
/// isn't re-entrant: don't enter it again while holding it.
/// </remarks>
public interface IModelGate
{
    /// <summary>
    /// Waits for the model to be free, and holds it until the returned lease is disposed.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller cancelled while waiting.</exception>
    Task<IDisposable> EnterAsync(CancellationToken cancellationToken = default);
}
