namespace Menlo.Api.Budget;

/// <summary>
/// How a run of the agent stands or ended.
/// </summary>
public enum AgentRunOutcome
{
    /// <summary>The run is still going.</summary>
    Running,

    /// <summary>The run finished.</summary>
    Completed,

    /// <summary>The run was stopped because it took longer than <c>Menlo:Agent:RunTimeout</c>.</summary>
    TimedOut,

    /// <summary>The run failed, or the app stopped while it ran.</summary>
    Failed
}

/// <summary>
/// One run of the agent.
/// </summary>
/// <param name="Year">The budget year the run judged.</param>
/// <param name="StartedAt">When the run started.</param>
/// <param name="FinishedAt">When it ended, or <see langword="null"/> while it runs.</param>
/// <param name="Outcome">How it stands or ended.</param>
/// <param name="Created">How many suggestions it made.</param>
/// <param name="Replaced">How many of its own suggestions it replaced because the figures moved.</param>
public sealed record AgentRunDto(
    int Year,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    AgentRunOutcome Outcome,
    int Created,
    int Replaced);

/// <summary>
/// What the agent is doing for a year.
/// </summary>
/// <param name="Running">Whether a run is going now.</param>
/// <param name="LastRun">The latest run since the app started, running or not, or <see langword="null"/> when there has
/// been none.</param>
/// <param name="ModelAvailable">Whether the model server answers. The rules need no model, so a run works without it.</param>
/// <param name="OpenSuggestions">How many suggestions of the agent are open in the year.</param>
/// <param name="QueuedProblems">The problems waiting for the model: the model was unavailable, or a pass timed out or
/// failed, so the next run picks them up. Empty when nothing waits.</param>
public sealed record AgentStatusDto(
    bool Running,
    AgentRunDto? LastRun,
    bool ModelAvailable,
    int OpenSuggestions,
    IReadOnlyList<QueuedProblemDto> QueuedProblems);
