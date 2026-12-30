namespace Menlo.Lib.Insights;

/// <summary>
/// Where Insights shows a story.
/// </summary>
public enum StoryTab
{
    /// <summary>It is large enough to think about.</summary>
    WorthThinkingAbout = 1,

    /// <summary>It is smaller.</summary>
    KeepAnEyeOnIt = 2,

    /// <summary>It is on plan or better.</summary>
    GoingWell = 3
}

/// <summary>
/// What Insights tells the household about something: what happened, what it means and what to consider.
/// </summary>
/// <param name="Key">What it is about, the same in every year: the first ID of its line.</param>
/// <param name="Tab">Where it is shown.</param>
/// <param name="Effect">Its effect in rand.</param>
/// <param name="Findings">What was found, one or more.</param>
/// <param name="Text">It in simple sentences.</param>
public sealed record Story(string Key, StoryTab Tab, decimal Effect, IReadOnlyList<Finding> Findings, StoryText Text);
