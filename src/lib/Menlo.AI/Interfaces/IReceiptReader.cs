using Menlo.Lib.Receipts.ValueObjects;

namespace Menlo.AI.Interfaces;

/// <summary>
/// Reads a receipt's photos with the vision model: one call, with every photo as a page of one slip.
/// </summary>
/// <remarks>
/// A read can take minutes, so run it as background work. It goes through <see cref="IModelGate"/>, and
/// <c>Menlo:AI:VisionTimeout</c> starts once the call is through the gate. Any exception other than the ones below
/// means the model could not be reached or failed to answer.
/// </remarks>
public interface IReceiptReader
{
    /// <summary>
    /// Reads the photos as the pages of one slip, in order. A reply that can't be understood reads as an empty
    /// <see cref="ReceiptReading"/>, not an error.
    /// </summary>
    /// <param name="photos">The photos, as JPEG bytes, in order.</param>
    /// <param name="started">Called once the model is free, just before the photos are sent.</param>
    /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
    /// <exception cref="TimeoutException">The model did not answer within <c>Menlo:AI:VisionTimeout</c>.</exception>
    /// <exception cref="ArgumentException">There are no photos.</exception>
    Task<ReceiptReading> ReadAsync(
        IReadOnlyList<byte[]> photos,
        Func<CancellationToken, Task>? started = null,
        CancellationToken cancellationToken = default);
}
