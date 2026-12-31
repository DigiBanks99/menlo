using Menlo.Lib.Insights;

namespace Menlo.AI.Interfaces;

/// <summary>
/// One answer of the model about a story, with what the check says of it.
/// </summary>
/// <param name="Text">The text, or <see langword="null"/> when the reply can't be understood.</param>
/// <param name="Refusal">Why it isn't shown, or <see langword="null"/> when it is.</param>
public sealed record StoryTry(WrittenText? Text, StoryRefusal? Refusal)
{
    /// <summary>How often a story is asked for. The second time the model knows what was wrong with the first.</summary>
    public const int Most = 2;
}

/// <summary>
/// Asks for a story and checks it.
/// </summary>
public static class StoryWriterExtensions
{
    extension(IStoryWriter writer)
    {
        /// <summary>
        /// Writes one story and checks it against its facts.
        /// </summary>
        /// <param name="facts">Its facts.</param>
        /// <param name="refused">The try before this one, which was refused, or <see langword="null"/> the first time.</param>
        /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
        public async Task<StoryTry> TryAsync(StoryFacts facts, StoryTry? refused, CancellationToken cancellationToken = default)
        {
            RefusedText? before = refused is { Refusal: { } refusal } ? new RefusedText(refused.Text, refusal) : null;
            WrittenText? text = await writer.WriteAsync(facts, before, cancellationToken);

            return new StoryTry(
                text,
                text is null ? new StoryRefusal(StoryRefusalReason.Unreadable, "It isn't the JSON that was asked for.") : StoryCheck.Check(text, facts));
        }
    }
}
