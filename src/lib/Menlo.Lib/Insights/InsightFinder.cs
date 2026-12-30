using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// Finds what is worth telling the household about a year: which costs rose, and what goes well.
/// </summary>
public static class InsightFinder
{
    /// <summary>
    /// Finds the stories of a year, from what was recorded up to the end of it.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="inflation">The inflation that counts for the year, or <see langword="null"/> when none is known.</param>
    /// <param name="year">The calendar year.</param>
    /// <returns>The stories by tab, the largest effect first.</returns>
    public static IReadOnlyList<Story> Find(HouseholdHistory history, Inflation? inflation, int year)
    {
        ArgumentNullException.ThrowIfNull(history);

        if (history.Years.FirstOrDefault(budget => budget.Year == year) is not { } chosen)
        {
            return [];
        }

        List<DateOnly> covered =
        [
            .. history.Years
                .Where(budget => budget.Year <= year)
                .SelectMany(budget => history.CoveredMonths(budget.Year).Select(month => new DateOnly(budget.Year, month, 1)))
        ];
        HashSet<DateOnly> counted = [.. covered];
        DateOnly earliestChange = covered.TakeLast(InsightRules.ClimbingFixedMonths).FirstOrDefault();
        decimal worthThinkingAbout = IncomeIn(chosen, covered.Where(month => month.Year == year)) * InsightRules.ThinkingShareOfIncome;
        bool isOver = year < history.CurrentMonth.Year;

        return
        [
            .. chosen.Lines
                .Select(line => LineHistory.Of(history.Years, counted, chosen, line))
                .Select(line => (Line: line, Finding: FindIn(line, inflation?.Percent, year, earliestChange)))
                .Where(found => found.Finding is not null)
                .Select(found => new Story(
                    found.Line.FirstId.Value.ToString(),
                    TabOf(found.Finding!, worthThinkingAbout),
                    found.Finding!.Effect,
                    [found.Finding],
                    StoryText.Of(found.Finding, year, isOver, history.Members)))
                .OrderBy(story => story.Tab)
                .ThenByDescending(story => story.Effect)
                .ThenBy(story => story.Findings[0].Line.Name, StringComparer.OrdinalIgnoreCase)
        ];
    }

    private static StoryTab TabOf(Finding finding, decimal worthThinkingAbout) => finding switch
    {
        { Kind: InsightKind.GoingWell } => StoryTab.GoingWell,
        _ when finding.Effect >= worthThinkingAbout => StoryTab.WorthThinkingAbout,
        _ => StoryTab.KeepAnEyeOnIt
    };

    private static decimal IncomeIn(HistoryYear year, IEnumerable<DateOnly> months)
    {
        Actuals recorded = year.Recorded.Household;
        List<HistoryLine> income = [.. year.Lines.Where(line => line.Direction == LineDirection.Income)];
        return months.Sum(month => income.Sum(line => recorded.ForLine(line.Id, month.Month) ?? 0m) + recorded.UnsortedIncomeTotal(month.Month));
    }

    // A line gives one finding: the kind that says most about it
    // The changes of a fixed line's climb count from the given month
    private static Finding? FindIn(LineHistory line, decimal? inflation, int year, DateOnly earliestChange)
    {
        if (line.In(year).Count == 0)
        {
            return null;
        }

        Finding? rise = line.Line switch
        {
            { Direction: LineDirection.Expense, Type: LineType.Fixed } =>
                Jump(line, inflation, year)
                ?? ClimbingFixed(line, inflation, year, earliestChange)
                ?? AboveInflationFixed(line, inflation, year),
            { Direction: LineDirection.Expense, Type: LineType.Variable } =>
                ClimbingVariable(line, inflation, year)
                ?? AboveInflationVariable(line, inflation, year),
            _ => null
        };

        return rise ?? GoingWell(line, year);
    }

    private static Finding? AboveInflationFixed(LineHistory line, decimal? inflation, int year)
    {
        IReadOnlyList<(LineMonth Now, LineMonth Before)> months = line.Comparable(year);
        return inflation is { } percent
            && months.Count > 0
            && months[^1] is var (now, before)
            && IsAbove(percent, now.Amount, before.Amount)
                ? Rise(InsightKind.AboveInflation, line, RiseOf(months), new Level(now.Amount, before.Amount), percent)
                : null;
    }

    private static Finding? AboveInflationVariable(LineHistory line, decimal? inflation, int year)
    {
        IReadOnlyList<(LineMonth Now, LineMonth Before)> months = line.Comparable(year);
        int higher = months.Count(month => month.Now.Amount > month.Before.Amount);
        return inflation is { } percent
            && months.Count >= InsightRules.ComparableMonths
            && higher * InsightRules.HigherOutOf >= months.Count * InsightRules.HigherIn
            && LevelOf(months) is var level
            && IsAbove(percent, level.Now, level.Before)
                ? Rise(InsightKind.AboveInflation, line, RiseOf(months), level, percent)
                : null;
    }

    private static Finding? ClimbingFixed(LineHistory line, decimal? inflation, int year, DateOnly earliestChange)
    {
        List<int> changes = [.. Enumerable.Range(1, line.Months.Count - 1).Where(i => line.Months[i].Amount != line.Months[i - 1].Amount).TakeLast(2)];
        if (changes.Count < 2
            || changes.Any(i => line.Months[i].Amount < line.Months[i - 1].Amount || line.Months[i].Month < earliestChange)
            || line.Months[changes[1]].Month.Year != year)
        {
            return null;
        }

        IReadOnlyList<(LineMonth Now, LineMonth Before)> months = line.Comparable(year);
        return Climb(line, months, inflation, year, line.Months[changes[0] - 1], line.Months[changes[1]]);
    }

    private static Finding? ClimbingVariable(LineHistory line, decimal? inflation, int year)
    {
        List<LineMonth> last = [.. line.Months.TakeLast(InsightRules.ClimbingMonths)];
        int rises = last.Index().Sum(month => last.Skip(month.Index + 1).Count(later => later.Amount > month.Item.Amount));
        if (last.Count < InsightRules.ClimbingMonths || rises < InsightRules.ClimbingPairs)
        {
            return null;
        }

        // The last months must be above the same ones last year, or a season would look like a climb
        IReadOnlyList<(LineMonth Now, LineMonth Before)> months = line.Comparable(year);
        List<LineMonth> end = [.. last.TakeLast(InsightRules.ClimbingEnds)];
        List<LineMonth> yearBefore = [.. line.Months.Where(month => end.Any(now => now.Month.AddYears(-1) == month.Month))];
        bool hasYearBefore = yearBefore.Count == end.Count;
        bool isSeason = hasYearBefore ? Total(end) <= Total(yearBefore) : line.Line.IsSeasonal;

        return isSeason ? null : Climb(line, hasYearBefore ? months : [], inflation, year, last[0], last[^1]);
    }

    private static Finding? Climb(
        LineHistory line,
        IReadOnlyList<(LineMonth Now, LineMonth Before)> comparable,
        decimal? inflation,
        int year,
        LineMonth from,
        LineMonth to)
    {
        Finding? finding = comparable.Count > 0
            ? Rise(InsightKind.Climbing, line, RiseOf(comparable), LevelOf(comparable), inflation)
            : Rise(InsightKind.Climbing, line, RiseSinceTheStart(line, year), level: null, inflation: null);

        return finding is null ? null : finding with
        {
            Facts = new Dictionary<FactName, decimal>(finding.Facts) { [FactName.From] = from.Amount, [FactName.To] = to.Amount },
            FromMonth = from.Month,
            ToMonth = to.Month
        };
    }

    // With no last year, the end of the climb against its start stands for each month of the year
    private static RiseIn RiseSinceTheStart(LineHistory line, int year)
    {
        List<LineMonth> climb = [.. line.Months.TakeLast(InsightRules.ClimbingMonths)];
        List<LineMonth> start = [.. climb.Take(InsightRules.ClimbingEnds)];
        List<LineMonth> end = [.. climb.TakeLast(InsightRules.ClimbingEnds)];
        int months = line.In(year).Count;

        return new RiseIn(
            (Total(end) / end.Count - Total(start) / start.Count) * months,
            Members(climb).ToDictionary(
                member => member,
                member => (Total(end, member) / end.Count - Total(start, member) / start.Count) * months));
    }

    private static Finding? Jump(LineHistory line, decimal? inflation, int year)
    {
        for (int i = line.Months.Count - InsightRules.JumpMonths; i > 0; i--)
        {
            LineMonth before = line.Months[i - 1];
            LineMonth first = line.Months[i];

            // It is news in the year in which it had stayed long enough
            if (VarianceBands.Judge(LineDirection.Expense, before.Amount, first.Amount).IsFine
                || line.Months[i + InsightRules.JumpMonths - 1].Month.Year != year
                || line.Months.Skip(i).Any(month => VarianceBands.Judge(LineDirection.Expense, first.Amount, month.Amount) != VarianceBand.OnPlan))
            {
                continue;
            }

            List<LineMonth> since = [.. line.Months.Skip(i).Where(month => month.Month.Year == year)];
            RiseIn rise = new(
                (first.Amount - before.Amount) * since.Count,
                Members([before, .. since]).ToDictionary(
                    member => member,
                    member => Total(since, member) - (before.ByMember.GetValueOrDefault(member) * since.Count)));

            Finding? finding = Rise(InsightKind.Jump, line, rise, new Level(first.Amount, before.Amount), inflation);
            return finding is null ? null : finding with
            {
                Facts = new Dictionary<FactName, decimal>(finding.Facts) { [FactName.From] = before.Amount, [FactName.To] = first.Amount },
                ToMonth = first.Month
            };
        }

        return null;
    }

    private static Finding? GoingWell(LineHistory line, int year)
    {
        List<LineMonth> months = [.. line.In(year).Where(month => month.Planned != 0m || month.Amount != 0m)];
        decimal planned = months.Sum(month => month.Planned);
        decimal recorded = Total(months);
        VarianceBand band = VarianceBands.Judge(line.Line.Direction, planned, recorded);
        if (months.Count < InsightRules.GoingWellMonths || recorded == 0m || !band.IsFine)
        {
            return null;
        }

        return new Finding(
            InsightKind.GoingWell,
            line.Line,
            line.Line.Direction == LineDirection.Income ? recorded - planned : planned - recorded,
            Member: null,
            new Dictionary<FactName, decimal>
            {
                [FactName.Planned] = planned,
                [FactName.Recorded] = recorded,
                [FactName.Months] = months.Count,
                [FactName.MonthsAsPlanned] = months.Count(month => month.Amount == month.Planned)
            })
        { Band = band };
    }

    // A line that costs less than before over the whole year is no rise, however it ended
    private static Finding? Rise(InsightKind kind, LineHistory line, RiseIn rise, Level? level, decimal? inflation)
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

        return new Finding(kind, line.Line, rise.Total, MemberBehind(rise), facts);
    }

    // Nobody is behind a rise that comes with one member paying what another paid before
    private static UserId? MemberBehind(RiseIn rise)
    {
        decimal most = rise.Total / 2m;
        return rise.ByMember.Values.Any(change => change < -most)
            ? null
            : rise.ByMember.Where(member => member.Value > most).Select(member => member.Key).ToList() is [var only] ? only : null;
    }

    private static bool IsAbove(decimal percent, decimal now, decimal before) => before > 0m && now * 100m > before * (100m + percent);

    private static RiseIn RiseOf(IReadOnlyList<(LineMonth Now, LineMonth Before)> months)
    {
        List<LineMonth> now = [.. months.Select(month => month.Now)];
        List<LineMonth> before = [.. months.Select(month => month.Before)];
        return new RiseIn(
            Total(now) - Total(before),
            Members([.. now, .. before]).ToDictionary(member => member, member => Total(now, member) - Total(before, member)));
    }

    private static Level LevelOf(IReadOnlyList<(LineMonth Now, LineMonth Before)> months) => months.Count == 0
        ? new Level(0m, 0m)
        : new Level(months.Average(month => month.Now.Amount), months.Average(month => month.Before.Amount));

    private static IEnumerable<UserId> Members(IEnumerable<LineMonth> months) => months.SelectMany(month => month.ByMember.Keys).Distinct();

    private static decimal Total(IEnumerable<LineMonth> months) => months.Sum(month => month.Amount);

    private static decimal Total(IEnumerable<LineMonth> months, UserId member) => months.Sum(month => month.ByMember.GetValueOrDefault(member));

    // What a line costs a month, now and before
    private sealed record Level(decimal Now, decimal Before);

    // How much more was recorded, and how much of it by each member
    private sealed record RiseIn(decimal Total, IReadOnlyDictionary<UserId, decimal> ByMember);
}
