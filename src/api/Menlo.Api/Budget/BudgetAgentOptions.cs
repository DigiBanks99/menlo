namespace Menlo.Api.Budget;

/// <summary>
/// When the budget agent runs and how long a run may take, bound from <c>Menlo:Agent</c>.
/// </summary>
public sealed class BudgetAgentOptions
{
    public const string SectionName = "Menlo:Agent";

    /// <summary>
    /// The local time (Africa/Johannesburg) the agent runs each night.
    /// </summary>
    public TimeOnly NightlyAt { get; init; } = new(2, 0);

    /// <summary>
    /// How long one run may take before it is stopped.
    /// </summary>
    public TimeSpan RunTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long one model call of a run may take, from when it is through the model gate, before it is stopped and
    /// its problems are queued for the next run.
    /// </summary>
    public TimeSpan PassTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// How late the worker may wake and still run. Past it the night is missed: a run is never made up for.
    /// </summary>
    public TimeSpan MissedAfter { get; init; } = TimeSpan.FromHours(1);
}
