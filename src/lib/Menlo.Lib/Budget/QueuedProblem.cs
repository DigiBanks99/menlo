namespace Menlo.Lib.Budget;

/// <summary>
/// A problem the model passes were to work on: a net that goes below zero in an open month. When the model is
/// unavailable, or a pass times out or fails, the problem waits for the next run.
/// </summary>
/// <param name="Net">The name of the member whose net it is, or the household's.</param>
/// <param name="Month">The first open month the planned net is below zero in, 1 to 12.</param>
public sealed record QueuedProblem(string Net, int Month)
{
    /// <summary>
    /// Finds the problems in a year: every net whose plan goes below zero in an open month. It is read by the rules, from
    /// the same nets the analysis agent is given, so it needs no model.
    /// </summary>
    /// <param name="nets">The year's nets.</param>
    /// <returns>The problems, in the order of the nets; none while every net stays at zero or above.</returns>
    public static IReadOnlyList<QueuedProblem> From(YearNets nets)
    {
        ArgumentNullException.ThrowIfNull(nets);

        return [.. nets.Nets.Where(n => n.FirstNegativeMonth is not null).Select(n => new QueuedProblem(n.Name, n.FirstNegativeMonth!.Value))];
    }
}
