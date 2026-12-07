using Menlo.Api.Budget;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The agent at the head of the Proposals section: Check now, what the last run did, and whether the model is offline.
/// </summary>
/// <param name="CheckUrl">The address Check now posts to.</param>
/// <param name="Running">Whether a run is going, so Check now has nothing to start.</param>
/// <param name="LastRun">What the latest run did, in words, or null when there has been none since the app started.</param>
/// <param name="Offline">The notice shown while the model server doesn't answer or problems wait for it, or null when
/// neither. It says how many problems are queued.</param>
public sealed record BudgetAgentModel(string CheckUrl, bool Running, string? LastRun, string? Offline)
{
    /// <summary>The notice shown while the model server doesn't answer.</summary>
    public const string OfflineNotice =
        "The agent's model is offline. It still checks the lines against their usual levels, but cannot look any deeper until the model is back.";

    /// <summary>The address that starts a run for a year, or joins the one that is going.</summary>
    public static string RunsUrl(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/agent/runs";

    /// <summary>Reads the agent's status for the section.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="status">How the agent stands.</param>
    public static BudgetAgentModel For(int year, AgentStatusDto status) =>
        new(
            RunsUrl(year),
            status.Running,
            status.LastRun is { } run ? Describe(run) : null,
            Notice(status));

    private static string? Notice(AgentStatusDto status)
    {
        int queued = status.QueuedProblems.Count;
        string waiting = queued switch
        {
            0 => string.Empty,
            1 => "1 problem is waiting for it and will be picked up by the next check.",
            _ => $"{queued.ToString(CultureInfo.InvariantCulture)} problems are waiting for it and will be picked up by the next check."
        };
        if (!status.ModelAvailable)
        {
            return queued == 0 ? OfflineNotice : $"{OfflineNotice} {waiting}";
        }

        return queued == 0 ? null : $"The agent's model didn't finish its last check. {waiting}";
    }

    private static string Describe(AgentRunDto run) => run.Outcome switch
    {
        AgentRunOutcome.Running => "Checking the budget now.",
        AgentRunOutcome.Completed => (run.Created + run.Replaced) switch
        {
            0 => "Last check found nothing new to suggest.",
            1 => "Last check made 1 suggestion.",
            var made => $"Last check made {made.ToString(CultureInfo.InvariantCulture)} suggestions."
        },
        AgentRunOutcome.TimedOut => "Last check took too long and was stopped.",
        _ => "Last check failed."
    };
}
