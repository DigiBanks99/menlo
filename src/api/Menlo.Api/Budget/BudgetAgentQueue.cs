using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;

namespace Menlo.Api.Budget;

/// <summary>
/// A problem waiting for the model, and why it waits.
/// </summary>
/// <param name="Net">The name of the member whose net goes below zero, or the household's.</param>
/// <param name="Month">The first open month it goes below zero in.</param>
/// <param name="Reason">Why the problem wasn't worked on: the model didn't answer, a pass timed out, or its answer was
/// invalid.</param>
public sealed record QueuedProblemDto(string Net, int Month, ModelPassFailure Reason);

/// <summary>
/// The problems that wait for the model, by year. A run that couldn't finish its model passes puts the year's problems
/// here, and the next run that finishes them takes them off. Like the runs, they are kept in memory: after a restart the
/// next run finds the problems again, because the rules read them from the budget.
/// </summary>
public sealed class BudgetAgentQueue
{
    private readonly object _lock = new();
    private readonly Dictionary<int, IReadOnlyList<QueuedProblemDto>> _queued = [];

    /// <summary>
    /// Queues a year's problems, replacing what was queued for it.
    /// </summary>
    /// <param name="year">The budget year.</param>
    /// <param name="problems">The problems the model passes didn't get to.</param>
    /// <param name="reason">Why they wait.</param>
    public void Queue(int year, IReadOnlyList<QueuedProblem> problems, ModelPassFailure reason)
    {
        ArgumentNullException.ThrowIfNull(problems);

        lock (_lock)
        {
            if (problems.Count == 0)
            {
                _queued.Remove(year);
                return;
            }

            _queued[year] = [.. problems.Select(p => new QueuedProblemDto(p.Net, p.Month, reason))];
        }
    }

    /// <summary>
    /// Takes a year's problems off the queue, because a run worked through them.
    /// </summary>
    /// <param name="year">The budget year.</param>
    public void Clear(int year)
    {
        lock (_lock)
        {
            _queued.Remove(year);
        }
    }

    /// <summary>
    /// Gets the problems waiting for a year.
    /// </summary>
    /// <param name="year">The budget year.</param>
    /// <returns>The problems; none when nothing waits.</returns>
    public IReadOnlyList<QueuedProblemDto> For(int year)
    {
        lock (_lock)
        {
            return _queued.TryGetValue(year, out IReadOnlyList<QueuedProblemDto>? problems) ? problems : [];
        }
    }
}
