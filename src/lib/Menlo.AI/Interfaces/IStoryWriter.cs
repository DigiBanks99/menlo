using Menlo.Lib.Insights;

namespace Menlo.AI.Interfaces;

/// <summary>
/// A text that was refused.
/// </summary>
/// <param name="Text">The text, or <see langword="null"/> when the reply wasn't one.</param>
/// <param name="Refusal">Why.</param>
public sealed record RefusedText(WrittenText? Text, StoryRefusal Refusal);

/// <summary>
/// Writes the stories of Insights with the chat model, one short text call each. It only gets facts that the rules worked
/// out, and it has no tools. What it writes isn't checked here.
/// </summary>
/// <remarks>
/// A call goes through <see cref="IModelGate"/> and gives it back when it is done, and <c>Menlo:AI:StoryTimeout</c> starts
/// once it is through the gate. Any exception other than the ones below means the model could not be reached or failed to
/// answer.
/// </remarks>
public interface IStoryWriter
{
    /// <summary>
    /// Gets the model and the version of the prompt that the texts are written with.
    /// </summary>
    StoryAuthor Author { get; }

    /// <summary>
    /// Writes one story.
    /// </summary>
    /// <param name="facts">Its facts.</param>
    /// <param name="refused">The text it wrote before and why that was refused, or <see langword="null"/> the first time.</param>
    /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
    /// <returns>The text, or <see langword="null"/> when the reply can't be understood.</returns>
    /// <exception cref="TimeoutException">The model did not answer within <c>Menlo:AI:StoryTimeout</c>.</exception>
    Task<WrittenText?> WriteAsync(StoryFacts facts, RefusedText? refused, CancellationToken cancellationToken = default);

    /// <summary>
    /// Looks for something that the rules missed, by connecting what they found.
    /// </summary>
    /// <param name="facts">What the rules found in the year.</param>
    /// <param name="year">What is true for the whole year.</param>
    /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
    /// <returns>At most <see cref="Noticed.Most"/> texts with the keys of the facts they use, or <see langword="null"/> when the reply can't be understood.</returns>
    /// <exception cref="TimeoutException">The model did not answer within <c>Menlo:AI:StoryTimeout</c>.</exception>
    Task<IReadOnlyList<WrittenText>?> NoticeAsync(IReadOnlyList<NoticedFact> facts, StoryFacts year, CancellationToken cancellationToken = default);
}
