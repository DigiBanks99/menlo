namespace Menlo.Api.Insights;

/// <summary>
/// Whether and how often Insights is worked out at night, how long a run may take and who writes its stories, bound from <c>Menlo:Insights</c>.
/// </summary>
public sealed class InsightsOptions
{
    public const string SectionName = "Menlo:Insights";

    /// <summary>
    /// Whether it runs at night. "Work it out again" on the page works either way.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// How many calendar days there are from one completed night to the next.
    /// </summary>
    public int EveryDays { get; init; } = 1;

    /// <summary>
    /// How long one run may take before it is stopped. The years that are done by then are kept.
    /// </summary>
    public TimeSpan RunTimeout { get; init; } = TimeSpan.FromHours(2);

    /// <summary>
    /// Whether the model writes the stories. While it is off, or when it can't, they are told in simple sentences.
    /// </summary>
    public bool Stories { get; init; }
}
