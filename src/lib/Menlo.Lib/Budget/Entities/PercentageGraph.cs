using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What each line's amount is worked out from: a percentage line follows its base (another line, or the earnings lines
/// of a payslip, whose sum is its gross), a tax line with a known tax follows its payslip's taxable income, the cash of a
/// package follows the package's funds, the interest and the capital of the home loan follow its extra payments, and a payslip's net pay follows every line of the payslip. It finds the lines to replan after a change, in the order they must be replanned in, and the cycles a change would make.
/// </summary>
/// <param name="lines">The lines, as they are or as a change that isn't made yet would leave them.</param>
/// <param name="payslips">The budget's payslips.</param>
internal sealed class PercentageGraph(IReadOnlyList<PercentageGraph.Shape> lines, IReadOnlyList<Payslip> payslips)
{
    /// <summary>
    /// The parts of a line that decide what its amount follows. The line can be one of the plan or a new line of a
    /// proposal.
    /// </summary>
    /// <param name="LineId">The line.</param>
    /// <param name="Name">The line's name.</param>
    /// <param name="PayslipId">The payslip the line is part of.</param>
    /// <param name="PayslipKind">What the line is on its payslip.</param>
    /// <param name="Percentage">The line's percentage.</param>
    internal sealed record Shape(LineId LineId, string Name, PayslipId? PayslipId, PayslipKind? PayslipKind, Percentage? Percentage)
    {
        /// <summary>Gets whether the line, as a company contribution, is taxed.</summary>
        public bool IsTaxed { get; init; } = true;

        /// <summary>Gets whether the line is a tax line worked out from its payslip's last known tax.</summary>
        public bool FollowsTaxableIncome { get; init; }

        /// <summary>Gets whether the line is the cash or a fund of its payslip's package.</summary>
        public bool FollowsPackage { get; init; }

        /// <summary>Gets the funds the line is left after, when it is the cash of its payslip's package.</summary>
        public IReadOnlyList<LineId> Funds { get; init; } = [];

        /// <summary>Gets the home loan's line for extra payments, when the line is the loan's interest or its capital.</summary>
        public LineId? ExtraPayments { get; init; }
    }

    /// <summary>
    /// Finds a chain of lines that leads from a line back to itself, the way a change would leave them.
    /// </summary>
    /// <param name="start">The line the change is to.</param>
    /// <returns>The names along the chain after <paramref name="start"/>, ending in its own name, such as
    /// "Net pay", "Tithe" for Tithe following Net pay, or <see langword="null"/> when the change makes no cycle.</returns>
    public IReadOnlyList<string>? CycleThrough(LineId start)
    {
        List<string> trail = [];
        return lines.FirstOrDefault(l => l.LineId == start) is { } line && Walk(line, start, [], trail) ? trail : null;
    }

    /// <summary>
    /// Gets the lines that follow a line, directly or through others, in the order they are replanned in: a line comes
    /// after everything it follows. A line that is in the chain twice, which a cycle in stored data would make, is
    /// returned once.
    /// </summary>
    /// <param name="roots">The lines that changed.</param>
    /// <param name="includeRoots">Whether the lines that changed are in the answer, ordered with the rest.</param>
    public IReadOnlyList<LineId> FollowersInOrder(IReadOnlyCollection<LineId> roots, bool includeRoots)
    {
        Dictionary<LineId, List<LineId>> followersOf = [];
        Dictionary<LineId, List<LineId>> followedBy = [];
        foreach (Shape line in lines)
        {
            foreach ((_, Shape followed) in Follows(line))
            {
                if (!followedBy.TryGetValue(line.LineId, out List<LineId>? followedList))
                {
                    followedBy[line.LineId] = followedList = [];
                }

                if (!followedList.Contains(followed.LineId))
                {
                    followedList.Add(followed.LineId);
                }

                if (!followersOf.TryGetValue(followed.LineId, out List<LineId>? followerList))
                {
                    followersOf[followed.LineId] = followerList = [];
                }

                if (!followerList.Contains(line.LineId))
                {
                    followerList.Add(line.LineId);
                }
            }
        }

        HashSet<LineId> rootIds = [.. roots];
        HashSet<LineId> closure = [.. rootIds];
        Queue<LineId> queue = new(closure);
        while (queue.Count > 0)
        {
            foreach (LineId follower in followersOf.GetValueOrDefault(queue.Dequeue()) ?? [])
            {
                if (closure.Add(follower))
                {
                    queue.Enqueue(follower);
                }
            }
        }

        // Kahn's order within the closure, in the order the budget holds the lines. What a cycle leaves is added as it is
        List<Shape> members = [.. lines.Where(l => closure.Contains(l.LineId))];
        Dictionary<LineId, int> waiting = members.ToDictionary(
            l => l.LineId,
            l => (followedBy.GetValueOrDefault(l.LineId) ?? []).Count(closure.Contains));
        List<LineId> ordered = [];
        HashSet<LineId> done = [];
        while (ordered.Count < members.Count)
        {
            Shape next = members.Find(l => !done.Contains(l.LineId) && waiting[l.LineId] == 0)
                ?? members.Find(l => !done.Contains(l.LineId))!;
            done.Add(next.LineId);
            ordered.Add(next.LineId);
            foreach (LineId follower in followersOf.GetValueOrDefault(next.LineId) ?? [])
            {
                if (waiting.ContainsKey(follower))
                {
                    waiting[follower]--;
                }
            }
        }

        return includeRoots ? ordered : [.. ordered.Where(l => !rootIds.Contains(l))];
    }

    /// <summary>
    /// Gets the lines whose percentage follows a line, or a payslip's gross when given one.
    /// </summary>
    /// <param name="lineId">The line followed, if any.</param>
    /// <param name="payslipId">The payslip whose gross is followed, if any.</param>
    public IReadOnlyList<Shape> FollowersOf(LineId? lineId, PayslipId? payslipId) =>
        [.. lines.Where(l => l.Percentage is { } p
            && ((lineId is not null && p.Base.LineId == lineId) || (payslipId is not null && p.Base.PayslipId == payslipId)))];

    // The lines a line follows, each with the name of what it follows when that isn't the line itself: a payslip's gross
    // or taxable income
    private IEnumerable<(string? Via, Shape Followed)> Follows(Shape line)
    {
        Payslip? ownNetPay = payslips.FirstOrDefault(p => p.NetPayLineId == line.LineId);
        if (ownNetPay is not null)
        {
            foreach (Shape member in lines.Where(l => l.PayslipId == ownNetPay.Id))
            {
                yield return (null, member);
            }

            yield break;
        }

        if (line.FollowsTaxableIncome)
        {
            string taxable = payslips.FirstOrDefault(p => p.Id == line.PayslipId) is { } taxed ? $"{taxed.Name} taxable income" : "taxable income";
            foreach (Shape member in lines.Where(l => l.PayslipId == line.PayslipId && CountsAsTaxable(l)))
            {
                yield return (taxable, member);
            }

            yield break;
        }

        if (line.FollowsPackage)
        {
            foreach (Shape fund in lines.Where(l => line.Funds.Contains(l.LineId)))
            {
                yield return (null, fund);
            }

            yield break;
        }

        if (line.ExtraPayments is { } extraPayments)
        {
            foreach (Shape extra in lines.Where(l => l.LineId == extraPayments))
            {
                yield return (null, extra);
            }

            yield break;
        }

        if (line.Percentage is not { } percentage)
        {
            yield break;
        }

        if (percentage.Base.LineId is { } baseLineId)
        {
            if (lines.FirstOrDefault(l => l.LineId == baseLineId) is { } baseLine)
            {
                yield return (null, baseLine);
            }

            yield break;
        }

        PayslipId basePayslipId = percentage.Base.PayslipId!.Value;
        string gross = payslips.FirstOrDefault(p => p.Id == basePayslipId) is { } payslip ? $"{payslip.Name} gross" : "gross";
        foreach (Shape earning in lines.Where(l => l.PayslipKind == PayslipKind.Earning && l.PayslipId == basePayslipId))
        {
            yield return (gross, earning);
        }
    }

    private static bool CountsAsTaxable(Shape line) =>
        line.PayslipKind is PayslipKind.Earning or PayslipKind.DeductionBeforeTax
        || (line.PayslipKind is PayslipKind.CompanyContribution && line.IsTaxed);

    private bool Walk(Shape current, LineId start, HashSet<LineId> visited, List<string> trail)
    {
        foreach ((string? via, Shape followed) in Follows(current))
        {
            int mark = trail.Count;
            if (via is not null)
            {
                trail.Add(via);
            }

            trail.Add(followed.Name);
            if (followed.LineId == start || (visited.Add(followed.LineId) && Walk(followed, start, visited, trail)))
            {
                return true;
            }

            trail.RemoveRange(mark, trail.Count - mark);
        }

        return false;
    }
}
