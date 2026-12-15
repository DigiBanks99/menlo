using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What each line's amount is worked out from: a percentage line follows its base (another line, or the earnings lines
/// of a payslip, whose sum is its gross), and a payslip's net pay follows every line of the payslip. It finds the lines
/// to replan after a change, in the order they must be replanned in, and the cycles a change would make.
/// </summary>
/// <param name="lines">The budget's lines.</param>
/// <param name="payslips">The budget's payslips.</param>
/// <param name="changed">A line as it would be after a change that isn't made yet, or <see langword="null"/> to read
/// the lines as they are.</param>
internal sealed class PercentageGraph(
    IReadOnlyList<Line> lines,
    IReadOnlyList<Payslip> payslips,
    PercentageGraph.Shape? changed = null)
{
    /// <summary>
    /// The parts of a line that decide what its amount follows.
    /// </summary>
    /// <param name="LineId">The line.</param>
    /// <param name="PayslipId">The payslip the line is part of.</param>
    /// <param name="PayslipKind">What the line is on its payslip.</param>
    /// <param name="Percentage">The line's percentage.</param>
    internal sealed record Shape(LineId LineId, PayslipId? PayslipId, PayslipKind? PayslipKind, Percentage? Percentage);

    /// <summary>
    /// Finds a chain of lines that leads from a line back to itself, the way a change would leave them.
    /// </summary>
    /// <param name="start">The line the change is to.</param>
    /// <returns>The names along the chain after <paramref name="start"/>, ending in its own name, such as
    /// "Net pay", "Tithe" for Tithe following Net pay, or <see langword="null"/> when the change makes no cycle.</returns>
    public IReadOnlyList<string>? CycleThrough(Line start)
    {
        List<string> trail = [];
        return Walk(start, start.Id, [], trail) ? trail : null;
    }

    /// <summary>
    /// Gets the lines that follow a line, directly or through others, in the order they are replanned in: a line comes
    /// after everything it follows. A line that is in the chain twice, which a cycle in stored data would make, is
    /// returned once.
    /// </summary>
    /// <param name="roots">The lines that changed.</param>
    /// <param name="includeRoots">Whether the lines that changed are in the answer, ordered with the rest.</param>
    public IReadOnlyList<Line> FollowersInOrder(IReadOnlyCollection<Line> roots, bool includeRoots)
    {
        Dictionary<LineId, List<Line>> followersOf = [];
        Dictionary<LineId, List<Line>> followedBy = [];
        foreach (Line line in lines)
        {
            foreach ((_, Line followed) in Follows(line))
            {
                if (!followedBy.TryGetValue(line.Id, out List<Line>? followedList))
                {
                    followedBy[line.Id] = followedList = [];
                }

                if (!followedList.Contains(followed))
                {
                    followedList.Add(followed);
                }

                if (!followersOf.TryGetValue(followed.Id, out List<Line>? followerList))
                {
                    followersOf[followed.Id] = followerList = [];
                }

                if (!followerList.Contains(line))
                {
                    followerList.Add(line);
                }
            }
        }

        HashSet<LineId> rootIds = [.. roots.Select(r => r.Id)];
        HashSet<LineId> closure = [.. rootIds];
        Queue<LineId> queue = new(closure);
        while (queue.Count > 0)
        {
            foreach (Line follower in followersOf.GetValueOrDefault(queue.Dequeue()) ?? [])
            {
                if (closure.Add(follower.Id))
                {
                    queue.Enqueue(follower.Id);
                }
            }
        }

        // Kahn's order within the closure, in the order the budget holds the lines. What a cycle leaves is added as it is
        List<Line> members = [.. lines.Where(l => closure.Contains(l.Id))];
        Dictionary<LineId, int> waiting = members.ToDictionary(
            l => l.Id,
            l => (followedBy.GetValueOrDefault(l.Id) ?? []).Count(f => closure.Contains(f.Id)));
        List<Line> ordered = [];
        HashSet<LineId> done = [];
        while (ordered.Count < members.Count)
        {
            Line next = members.Find(l => !done.Contains(l.Id) && waiting[l.Id] == 0)
                ?? members.Find(l => !done.Contains(l.Id))!;
            done.Add(next.Id);
            ordered.Add(next);
            foreach (Line follower in followersOf.GetValueOrDefault(next.Id) ?? [])
            {
                if (waiting.ContainsKey(follower.Id))
                {
                    waiting[follower.Id]--;
                }
            }
        }

        return includeRoots ? ordered : [.. ordered.Where(l => !rootIds.Contains(l.Id))];
    }

    /// <summary>
    /// Gets the lines whose percentage follows a line, or a payslip's gross when given one.
    /// </summary>
    /// <param name="lineId">The line followed, if any.</param>
    /// <param name="payslipId">The payslip whose gross is followed, if any.</param>
    public IReadOnlyList<Line> FollowersOf(LineId? lineId, PayslipId? payslipId) =>
        [.. lines.Where(l => ShapeOf(l).Percentage is { } p
            && ((lineId is not null && p.Base.LineId == lineId) || (payslipId is not null && p.Base.PayslipId == payslipId)))];

    // The lines a line follows, each with the name of what it follows when that isn't the line itself: a payslip's gross
    private IEnumerable<(string? Via, Line Followed)> Follows(Line line)
    {
        Payslip? ownNetPay = payslips.FirstOrDefault(p => p.NetPayLineId == line.Id);
        if (ownNetPay is not null)
        {
            foreach (Line member in lines.Where(l => ShapeOf(l).PayslipId == ownNetPay.Id))
            {
                yield return (null, member);
            }

            yield break;
        }

        if (ShapeOf(line).Percentage is not { } percentage)
        {
            yield break;
        }

        if (percentage.Base.LineId is { } baseLineId)
        {
            if (lines.FirstOrDefault(l => l.Id == baseLineId) is { } baseLine)
            {
                yield return (null, baseLine);
            }

            yield break;
        }

        PayslipId basePayslipId = percentage.Base.PayslipId!.Value;
        string gross = payslips.FirstOrDefault(p => p.Id == basePayslipId) is { } payslip ? $"{payslip.Name} gross" : "gross";
        foreach (Line earning in lines.Where(l => ShapeOf(l) is { PayslipKind: PayslipKind.Earning } s && s.PayslipId == basePayslipId))
        {
            yield return (gross, earning);
        }
    }

    private bool Walk(Line current, LineId start, HashSet<LineId> visited, List<string> trail)
    {
        foreach ((string? via, Line followed) in Follows(current))
        {
            int mark = trail.Count;
            if (via is not null)
            {
                trail.Add(via);
            }

            trail.Add(followed.Name);
            if (followed.Id == start || (visited.Add(followed.Id) && Walk(followed, start, visited, trail)))
            {
                return true;
            }

            trail.RemoveRange(mark, trail.Count - mark);
        }

        return false;
    }

    private Shape ShapeOf(Line line) =>
        changed is not null && changed.LineId == line.Id
            ? changed
            : new Shape(line.Id, line.PayslipId, line.PayslipKind, line.Percentage);
}
