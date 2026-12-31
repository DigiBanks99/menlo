using Menlo.Lib.Purchases.Entities;

namespace Menlo.AI.Interfaces;

/// <summary>
/// Turns texts into vectors with <c>Menlo:AI:EmbeddingModel</c>, so that their meaning can be compared.
/// </summary>
/// <remarks>
/// It goes through <see cref="IModelGate"/>. Any exception other than the ones below means the model could not be reached or
/// failed to answer.
/// </remarks>
public interface IEmbedder
{
    /// <summary>The most texts one call may have, so that other calls get their turn in between.</summary>
    const int MaxTexts = 32;

    /// <summary>Gets the name of the model, or <see langword="null"/> when there is none and nothing can be compared.</summary>
    string? Model { get; }

    /// <summary>
    /// Makes the vector of each text.
    /// </summary>
    /// <param name="texts">The texts exactly as the model must get them, at most <see cref="MaxTexts"/>.</param>
    /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
    /// <returns>One vector per text, in the same order.</returns>
    /// <exception cref="InvalidOperationException">There is no model, or it didn't answer every text.</exception>
    /// <exception cref="TimeoutException">The model did not answer in time.</exception>
    Task<IReadOnlyList<TextVector>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
}
