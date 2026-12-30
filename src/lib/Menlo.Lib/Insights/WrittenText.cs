namespace Menlo.Lib.Insights;

/// <summary>
/// What the model wrote about a story. It is shown only after <see cref="StoryCheck"/> accepted it, and always as plain
/// text.
/// </summary>
/// <param name="Title">The conclusion.</param>
/// <param name="Sentence">The figures behind it.</param>
/// <param name="Meaning">What it means.</param>
/// <param name="PossibleCauses">What could be behind it, which are guesses, or none.</param>
/// <param name="Options">What to consider, or none.</param>
public sealed record WrittenText(
    string Title,
    string Sentence,
    string Meaning,
    IReadOnlyList<string> PossibleCauses,
    IReadOnlyList<string> Options)
{
    /// <summary>Gets the keys of the facts it used, for something the model noticed, or none for a story of the rules.</summary>
    public IReadOnlyList<string> UsedFacts { get; init; } = [];
}

/// <summary>
/// Who wrote a text: another one could write it differently, so its texts are asked for again.
/// </summary>
/// <param name="Model">The model's name.</param>
/// <param name="PromptVersion">The version of the prompt.</param>
public sealed record StoryAuthor(string Model, int PromptVersion);
