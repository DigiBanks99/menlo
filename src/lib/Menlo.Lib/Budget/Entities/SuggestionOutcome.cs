namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What came of the agent offering a suggestion for a line.
/// </summary>
public enum SuggestionOutcome
{
    /// <summary>A new suggestion was made.</summary>
    Created = 1,

    /// <summary>The line's open suggestion for that trigger was replaced because the figures moved.</summary>
    Replaced = 2,

    /// <summary>The line's open suggestion for that trigger already says the same, so nothing changed.</summary>
    Unchanged = 3,

    /// <summary>A member has worked on the line's open suggestion for that trigger, so it was left alone.</summary>
    LeftAlone = 4,

    /// <summary>A member dismissed this suggestion and the line isn't doing worse, so it wasn't made again.</summary>
    Remembered = 5,

    /// <summary>The finding isn't one a follow can answer, the plan already plans the recent level, or the preview
    /// didn't show the change taking effect, so nothing was suggested.</summary>
    NothingToFollow = 6
}

/// <summary>
/// The outcome of offering a suggestion, with the suggestion when there is one.
/// </summary>
/// <param name="Outcome">What came of it.</param>
/// <param name="Proposal">The suggestion made, replaced or left as it is; <see langword="null"/> when it was
/// remembered as dismissed.</param>
public sealed record SuggestionResult(SuggestionOutcome Outcome, Proposal? Proposal);
