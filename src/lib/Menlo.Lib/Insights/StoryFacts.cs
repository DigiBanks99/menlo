using System.Security.Cryptography;
using System.Text.Json;

namespace Menlo.Lib.Insights;

/// <summary>
/// A figure in the facts that says which way something went.
/// </summary>
/// <param name="Figure">The figure as it is written: how much more or less, or what it came to.</param>
/// <param name="IsUp">Whether it went up, or is more.</param>
/// <param name="From">What it came from as it is written, or <see langword="null"/> for a difference.</param>
public sealed record FigureMove(string Figure, bool IsUp, string? From = null);

/// <summary>
/// What the model gets to write about one story. Every figure is worked out and written as it must appear.
/// </summary>
/// <param name="Facts">The facts in sentences.</param>
/// <param name="Names">The names in them: of lines, categories, members, merchants and triggers.</param>
/// <param name="Moves">Which way their figures went.</param>
public sealed record StoryFacts(IReadOnlyList<string> Facts, IReadOnlyList<string> Names, IReadOnlyList<FigureMove> Moves)
{
    /// <summary>
    /// Puts facts together, each of them once.
    /// </summary>
    /// <param name="parts">The facts.</param>
    public static StoryFacts Join(IReadOnlyList<StoryFacts> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        return new(
            [.. parts.SelectMany(part => part.Facts).Distinct()],
            [.. parts.SelectMany(part => part.Names).Distinct()],
            [.. parts.SelectMany(part => part.Moves).Distinct()]);
    }

    /// <summary>
    /// Makes the hash that a story's text is kept by, so that the same facts never cost the model twice.
    /// </summary>
    /// <param name="author">Who writes the text.</param>
    public string HashFor(StoryAuthor author) => Hash(new { Author = author, Story = this });

    /// <summary>
    /// Makes the hash that what the model noticed in a year is kept by.
    /// </summary>
    /// <param name="facts">The facts it may connect.</param>
    /// <param name="year">What is true for the whole year.</param>
    /// <param name="author">Who writes the texts.</param>
    public static string HashFor(IReadOnlyList<NoticedFact> facts, StoryFacts year, StoryAuthor author) => Hash(new
    {
        Author = author,
        Year = year,
        Noticed = facts.Select(fact => new { fact.Key, Story = fact.Story.Key, fact.Facts })
    });

    private static string Hash(object facts) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(facts)));
}
