using Menlo.Lib.Budget;
using System.Text.Json.Serialization;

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
/// <param name="Key">What it is about, the same in every year: the first ID of its line, the full name of its category, or
/// what else tells it from the others.</param>
/// <param name="Tab">Where it is shown.</param>
/// <param name="Effect">Its effect in rand: the largest of its findings. They are never added up, because two of them can
/// count the same rand.</param>
/// <param name="Findings">What was found, the largest effect first.</param>
/// <param name="Text">It in simple sentences, or as the model wrote it.</param>
public sealed record Story(string Key, StoryTab Tab, decimal Effect, IReadOnlyList<Finding> Findings, StoryText Text)
{
    /// <summary>Gets the line whose figures say most about it: the one with the largest effect, or <see langword="null"/> when it isn't about a line or a category.</summary>
    public HistoryLine? Line { get; init; }

    /// <summary>Gets whether the model found it, by connecting what the rules found.</summary>
    public bool IsNoticed { get; init; }

    /// <summary>Gets whether all there is to say is that it is on plan. The simple sentence says that already, so the model isn't asked.</summary>
    [JsonIgnore]
    public bool IsOnPlan => Findings.All(finding => finding.Kind == InsightKind.GoingWell && finding.Band != VarianceBand.Better);

    /// <summary>Gets the hash that the model's text is kept by, or <see langword="null"/> when it is told in simple sentences.</summary>
    public string? TextHash { get; init; }
}
