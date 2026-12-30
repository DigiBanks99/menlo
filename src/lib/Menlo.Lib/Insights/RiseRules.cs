using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// The rules for costs that rise: a jump, a climb and a rise above inflation.
/// </summary>
internal static class RiseRules
{
    /// <summary>
    /// Finds the rise of a line. When more than one kind fits, it is the one that says most.
    /// </summary>
    public static Finding? Of(LineHistory line, YearInView view) => line.Line.Type switch
    {
        LineType.Fixed =>
            Jump(line.Costs, view)
            ?? ClimbingFixed(line.Costs, view)
            ?? AboveInflationFixed(line.Costs, view),
        LineType.Variable => Of(line.Costs, view),
        _ => null
    };

    /// <summary>
    /// Finds the rise of a variable line, a category or all costs.
    /// </summary>
    public static Finding? Of(CostHistory costs, YearInView view) =>
        costs.In(view.Year).Count == 0 ? null : ClimbingVariable(costs, view) ?? AboveInflationVariable(costs, view);

    /// <summary>
    /// Whether an amount is above the one before by more than inflation.
    /// </summary>
    public static bool IsAbove(decimal percent, decimal now, decimal before) => before > 0m && now * 100m > before * (100m + percent);

    private static Finding? AboveInflationFixed(CostHistory costs, YearInView view)
    {
        IReadOnlyList<(CostMonth Now, CostMonth Before)> months = costs.Comparable(view.Year);
        return view.Inflation is { } percent
            && months.Count > 0
            && months[^1] is var (now, before)
            && IsAbove(percent, now.Amount, before.Amount)
                ? Rise(InsightKind.AboveInflation, costs, RiseOf(months), new Level(now.Amount, before.Amount), percent)
                : null;
    }

    private static Finding? AboveInflationVariable(CostHistory costs, YearInView view)
    {
        IReadOnlyList<(CostMonth Now, CostMonth Before)> months = costs.Comparable(view.Year);
        int higher = months.Count(month => month.Now.Amount > month.Before.Amount);
        return view.Inflation is { } percent
            && months.Count >= InsightRules.ComparableMonths
            && higher * InsightRules.HigherOutOf >= months.Count * InsightRules.HigherIn
            && LevelOf(months) is var level
            && IsAbove(percent, level.Now, level.Before)
                ? Rise(InsightKind.AboveInflation, costs, RiseOf(months), level, percent)
                : null;
    }

    private static Finding? ClimbingFixed(CostHistory costs, YearInView view)
    {
        DateOnly earliestChange = view.Covered.TakeLast(InsightRules.ClimbingFixedMonths).FirstOrDefault();
        List<int> changes = [.. Enumerable.Range(1, Math.Max(0, costs.Months.Count - 1)).Where(i => costs.Months[i].Amount != costs.Months[i - 1].Amount).TakeLast(2)];
        if (changes.Count < 2
            || changes.Any(i => costs.Months[i].Amount < costs.Months[i - 1].Amount || costs.Months[i].Month < earliestChange)
            || costs.Months[changes[1]].Month.Year != view.Year)
        {
            return null;
        }

        IReadOnlyList<(CostMonth Now, CostMonth Before)> months = costs.Comparable(view.Year);
        return Climb(costs, months, view, costs.Months[changes[0] - 1], costs.Months[changes[1]]);
    }

    private static Finding? ClimbingVariable(CostHistory costs, YearInView view)
    {
        List<CostMonth> last = [.. costs.Months.TakeLast(InsightRules.ClimbingMonths)];
        int rises = last.Index().Sum(month => last.Skip(month.Index + 1).Count(later => later.Amount > month.Item.Amount));
        if (last.Count < InsightRules.ClimbingMonths || rises < InsightRules.ClimbingPairs)
        {
            return null;
        }

        // The last months must be above the same ones last year, or a season would look like a climb
        IReadOnlyList<(CostMonth Now, CostMonth Before)> months = costs.Comparable(view.Year);
        List<CostMonth> end = [.. last.TakeLast(InsightRules.ClimbingEnds)];
        List<CostMonth> yearBefore = [.. costs.Months.Where(month => end.Any(now => now.Month.AddYears(-1) == month.Month))];
        bool hasYearBefore = yearBefore.Count == end.Count;
        bool isSeason = hasYearBefore ? Total(end) <= Total(yearBefore) : costs.IsSeasonal;

        return isSeason ? null : Climb(costs, hasYearBefore ? months : [], view, last[0], last[^1]);
    }

    private static Finding? Climb(
        CostHistory costs,
        IReadOnlyList<(CostMonth Now, CostMonth Before)> comparable,
        YearInView view,
        CostMonth from,
        CostMonth to)
    {
        Finding? finding = comparable.Count > 0
            ? Rise(InsightKind.Climbing, costs, RiseOf(comparable), LevelOf(comparable), view.Inflation)
            : Rise(InsightKind.Climbing, costs, RiseSinceTheStart(costs, view.Year), level: null, inflation: null);

        return finding is null ? null : finding with
        {
            Facts = new Dictionary<FactName, decimal>(finding.Facts) { [FactName.From] = from.Amount, [FactName.To] = to.Amount },
            FromMonth = from.Month,
            ToMonth = to.Month
        };
    }

    // With no last year, the end of the climb against its start stands for each month of the year
    private static RiseIn RiseSinceTheStart(CostHistory costs, int year)
    {
        List<CostMonth> climb = [.. costs.Months.TakeLast(InsightRules.ClimbingMonths)];
        List<CostMonth> start = [.. climb.Take(InsightRules.ClimbingEnds)];
        List<CostMonth> end = [.. climb.TakeLast(InsightRules.ClimbingEnds)];
        int months = costs.In(year).Count;

        return new RiseIn(
            (Total(end) / end.Count - Total(start) / start.Count) * months,
            Members(climb).ToDictionary(
                member => member,
                member => (Total(end, member) / end.Count - Total(start, member) / start.Count) * months));
    }

    private static Finding? Jump(CostHistory costs, YearInView view)
    {
        for (int i = costs.Months.Count - InsightRules.JumpMonths; i > 0; i--)
        {
            CostMonth before = costs.Months[i - 1];
            CostMonth first = costs.Months[i];

            // It is news in the year in which it had stayed long enough
            if (VarianceBands.Judge(LineDirection.Expense, before.Amount, first.Amount).IsFine
                || costs.Months[i + InsightRules.JumpMonths - 1].Month.Year != view.Year
                || costs.Months.Skip(i).Any(month => VarianceBands.Judge(LineDirection.Expense, first.Amount, month.Amount) != VarianceBand.OnPlan))
            {
                continue;
            }

            List<CostMonth> since = [.. costs.Months.Skip(i).Where(month => month.Month.Year == view.Year)];
            RiseIn rise = new(
                (first.Amount - before.Amount) * since.Count,
                Members([before, .. since]).ToDictionary(
                    member => member,
                    member => Total(since, member) - (before.ByMember.GetValueOrDefault(member) * since.Count)));

            Finding? finding = Rise(InsightKind.Jump, costs, rise, new Level(first.Amount, before.Amount), view.Inflation);
            return finding is null ? null : finding with
            {
                Facts = new Dictionary<FactName, decimal>(finding.Facts) { [FactName.From] = before.Amount, [FactName.To] = first.Amount },
                ToMonth = first.Month
            };
        }

        return null;
    }

    // A line that costs less than before over the whole year is no rise, however it ended
    private static Finding? Rise(InsightKind kind, CostHistory costs, RiseIn rise, Level? level, decimal? inflation)
    {
        if (rise.Total <= 0m)
        {
            return null;
        }

        Dictionary<FactName, decimal> facts = [];
        if (level is { Before: > 0m } and var (now, before))
        {
            facts[FactName.AMonthNow] = now;
            facts[FactName.AMonthBefore] = before;
            facts[FactName.RisePercent] = (now - before) / before * 100m;

            if (inflation is { } percent && now > before)
            {
                decimal explained = Math.Clamp(before * percent / 100m, 0m, now - before);
                facts[FactName.InflationPercent] = percent;
                facts[FactName.InflationAMonth] = explained;
                facts[FactName.RestAMonth] = now - before - explained;
                facts[FactName.SavingAYear] = (now - before - explained) * PlanCalculator.MonthsInYear;
            }
        }

        return new Finding(kind, costs.About, rise.Total, MemberBehind(rise), facts);
    }

    // Nobody is behind a rise that comes with one member paying what another paid before
    private static UserId? MemberBehind(RiseIn rise)
    {
        decimal most = rise.Total / 2m;
        return rise.ByMember.Values.Any(change => change < -most)
            ? null
            : rise.ByMember.Where(member => member.Value > most).Select(member => member.Key).ToList() is [var only] ? only : null;
    }

    private static RiseIn RiseOf(IReadOnlyList<(CostMonth Now, CostMonth Before)> months)
    {
        List<CostMonth> now = [.. months.Select(month => month.Now)];
        List<CostMonth> before = [.. months.Select(month => month.Before)];
        return new RiseIn(
            Total(now) - Total(before),
            Members([.. now, .. before]).ToDictionary(member => member, member => Total(now, member) - Total(before, member)));
    }

    private static Level LevelOf(IReadOnlyList<(CostMonth Now, CostMonth Before)> months) => months.Count == 0
        ? new Level(0m, 0m)
        : new Level(months.Average(month => month.Now.Amount), months.Average(month => month.Before.Amount));

    private static IEnumerable<UserId> Members(IEnumerable<CostMonth> months) => months.SelectMany(month => month.ByMember.Keys).Distinct();

    private static decimal Total(IEnumerable<CostMonth> months) => months.Sum(month => month.Amount);

    private static decimal Total(IEnumerable<CostMonth> months, UserId member) => months.Sum(month => month.ByMember.GetValueOrDefault(member));

    // What a line costs a month, now and before
    private sealed record Level(decimal Now, decimal Before);

    // How much more was recorded, and how much of it by each member
    private sealed record RiseIn(decimal Total, IReadOnlyDictionary<UserId, decimal> ByMember);
}
