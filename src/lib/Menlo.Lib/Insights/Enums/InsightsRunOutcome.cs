namespace Menlo.Lib.Insights.Enums;

/// <summary>
/// How a run of Insights ended.
/// </summary>
public enum InsightsRunOutcome
{
    /// <summary>It got through every year.</summary>
    Completed = 1,

    /// <summary>It took too long and was stopped.</summary>
    TimedOut = 2,

    /// <summary>Something went wrong.</summary>
    Failed = 3
}
