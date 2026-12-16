using Microsoft.Extensions.AI;

namespace Menlo.AI.Interfaces;

/// <summary>
/// Vision service: reads images, such as photos of hand-written notes, with the vision model.
/// </summary>
/// <remarks>
/// Accepted media types are <c>image/jpeg</c>, <c>image/png</c> and <c>image/webp</c>. A call can take minutes on the
/// production VM, so run it as background work. Every call goes through <see cref="IModelGate"/>, and the timeout starts once it is through. A call that runs past <c>Menlo:AI:VisionTimeout</c> is cancelled and
/// throws <see cref="TimeoutException"/>.
/// </remarks>
public interface IVisionService
{
    /// <summary>
    /// Ask the vision model about an image.
    /// </summary>
    /// <exception cref="ArgumentException">The image is empty, its media type is not supported, or the prompt is blank.</exception>
    Task<string> AnalyzeImageAsync(byte[] imageData, string mediaType, string prompt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ask the vision model about several images sent together in one message, such as the pages of one slip.
    /// </summary>
    /// <param name="images">The images, in order. All have the same <paramref name="mediaType"/>.</param>
    /// <param name="mediaType">The media type of every image.</param>
    /// <param name="prompt">What to ask.</param>
    /// <param name="responseFormat">Ask for structured output, such as JSON in a schema. Null for free text.</param>
    /// <param name="started">Called once the model is free (through <see cref="IModelGate"/>), just before the call is sent.</param>
    /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
    /// <exception cref="ArgumentException">There are no images, one is empty, its media type is not supported, or the prompt is blank.</exception>
    Task<string> AnalyzeImagesAsync(
        IReadOnlyList<byte[]> images,
        string mediaType,
        string prompt,
        ChatResponseFormat? responseFormat = null,
        Func<CancellationToken, Task>? started = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Transcribe the hand-written text in an image.
    /// </summary>
    /// <exception cref="ArgumentException">The image is empty or its media type is not supported.</exception>
    Task<string> ExtractTextAsync(byte[] imageData, string mediaType, CancellationToken cancellationToken = default);
}
