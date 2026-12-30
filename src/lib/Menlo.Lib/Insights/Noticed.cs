namespace Menlo.Lib.Insights;

/// <summary>
/// A finding that the model may connect with others.
/// </summary>
/// <param name="Key">The short key the model names it by, such as "F3".</param>
/// <param name="Story">The story it is in.</param>
/// <param name="Finding">The finding.</param>
/// <param name="Facts">What the model gets about it.</param>
public sealed record NoticedFact(string Key, Story Story, Finding Finding, StoryFacts Facts);

/// <summary>
/// Stories that the model found by connecting what the rules found.
/// </summary>
public static class Noticed
{
    /// <summary>How many of them a year has at most.</summary>
    public const int Most = 2;

    /// <summary>
    /// Checks a text as <see cref="StoryCheck"/> does, against the facts it says it used, which must be of at least two
    /// stories.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="offered">The facts that the model could use.</param>
    /// <param name="year">What is true for the whole year.</param>
    /// <returns>Why it is refused, or <see langword="null"/> when it may be shown.</returns>
    public static StoryRefusal? Check(WrittenText text, IReadOnlyList<NoticedFact> offered, StoryFacts year)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<NoticedFact> used = Used(text, offered);
        if (text.UsedFacts.Any(key => used.All(fact => fact.Key != key)))
        {
            return new StoryRefusal(StoryRefusalReason.Connection, "It names a fact that wasn't offered.");
        }

        return used.Select(fact => fact.Story.Key).Distinct().Count() < 2
            ? new StoryRefusal(StoryRefusalReason.Connection, "It doesn't connect facts of two stories.")
            : StoryCheck.Check(text, StoryFacts.Join([year, .. used.Select(fact => fact.Facts)]));
    }

    /// <summary>
    /// Makes a story of a text that passed the check. It has no effect of its own, because only rules work out figures.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="offered">The facts that the model could use.</param>
    /// <param name="hash">What the text is kept by.</param>
    public static Story ToStory(WrittenText text, IReadOnlyList<NoticedFact> offered, string hash)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<NoticedFact> used = [.. Used(text, offered).OrderByDescending(fact => fact.Finding.Effect)];
        IEnumerable<string> stories = used.Select(fact => fact.Story.Key).Distinct().Order(StringComparer.Ordinal);

        return new Story(
            $"noticed:{string.Join('+', stories)}",
            StoryTab.KeepAnEyeOnIt,
            Effect: 0m,
            [.. used.Select(fact => fact.Finding)],
            new StoryText(string.Empty, string.Empty, [], Meaning: null, []).With(text))
        {
            Line = used.Select(fact => fact.Finding.Line).FirstOrDefault(line => line is not null),
            IsNoticed = true,
            TextHash = hash
        };
    }

    private static List<NoticedFact> Used(WrittenText text, IReadOnlyList<NoticedFact> offered) =>
        [.. offered.Where(fact => text.UsedFacts.Contains(fact.Key))];
}
