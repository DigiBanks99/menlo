using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// A month of a line. A month that isn't covered has no amounts.
/// </summary>
/// <param name="Month">The first of the month.</param>
/// <param name="Planned">What was planned.</param>
/// <param name="Recorded">What was recorded.</param>
public sealed record MonthFigures(DateOnly Month, decimal? Planned, decimal? Recorded);

/// <summary>
/// Why a line's plan changed.
/// </summary>
public union PlanCause(KnownChange, TypedAmount);

/// <summary>
/// A change in a line's plan that Menlo knows the cause of.
/// </summary>
/// <param name="Month">The first of the month it starts in.</param>
/// <param name="Cause">The cause.</param>
public sealed record LineChange(DateOnly Month, PlanCause Cause);

/// <summary>
/// What a line comes to in the latest year with a covered month, next to the year before.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Month">The month it is for, from 1 to 12, or <see langword="null"/> when it is an average of the year's months.</param>
/// <param name="Now">The amount a month.</param>
/// <param name="Before">The same a year before, over the same months, or <see langword="null"/> when no month can be compared.</param>
public sealed record LineLevel(int Year, int? Month, decimal Now, decimal? Before)
{
    /// <summary>Gets the change on the year before in percent, or <see langword="null"/> when there is nothing to compare with.</summary>
    public decimal? ChangePercent => Before is > 0m and var before ? (Now - before) / before * 100m : null;
}

/// <summary>
/// A line over every year it has: what was planned and recorded, and the changes that Menlo knows the cause of.
/// </summary>
/// <param name="Budget">The latest year it is in.</param>
/// <param name="Line">The line, as that year's budget has it.</param>
/// <param name="Months">Every month from January of the first year with a covered month to the last covered month.</param>
/// <param name="Changes">The changes with a known cause in those months, in order.</param>
/// <param name="Level">What it comes to now, or <see langword="null"/> when no month counts.</param>
public sealed record LineOverYears(
    HistoryYear Budget,
    HistoryLine Line,
    IReadOnlyList<MonthFigures> Months,
    IReadOnlyList<LineChange> Changes,
    LineLevel? Level)
{
    /// <summary>
    /// Follows a line through the years.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="line">The line of any year.</param>
    /// <returns>The line, or <see langword="null"/> when no year has it.</returns>
    public static LineOverYears? Of(HouseholdHistory history, LineId line)
    {
        ArgumentNullException.ThrowIfNull(history);

        IReadOnlyList<(HistoryYear Year, HistoryLine Line)> chain = history.FollowEverywhere(line);
        if (chain.Count == 0)
        {
            return null;
        }

        List<MonthFigures> months =
        [
            .. chain
                .SkipWhile(then => history.CoveredMonths(then.Year.Year).Count == 0)
                .SelectMany(then =>
                {
                    IReadOnlyList<int> covered = history.CoveredMonths(then.Year.Year);
                    return Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => covered.Contains(month)
                        ? new MonthFigures(
                            new DateOnly(then.Year.Year, month, 1),
                            then.Line.Planned[month - 1],
                            then.Year.Recorded.Household.ForLine(then.Line.Id, month) ?? 0m)
                        : new MonthFigures(new DateOnly(then.Year.Year, month, 1), Planned: null, Recorded: null));
                })
        ];
        months = [.. months.Take(months.FindLastIndex(month => month.Recorded is not null) + 1)];

        return new LineOverYears(
            chain[^1].Year,
            chain[^1].Line,
            months,
            [.. ChangesIn(chain).Where(change => months.Count > 0 && change.Month >= months[0].Month && change.Month <= months[^1].Month)],
            LevelIn(history, chain));
    }

    // The next year starts with the amounts this one ends with, so a typed amount is only a cause when it is another one
    private static IEnumerable<LineChange> ChangesIn(IReadOnlyList<(HistoryYear Year, HistoryLine Line)> chain)
    {
        decimal? before = null;
        foreach ((HistoryYear year, HistoryLine line) in chain)
        {
            decimal? typed = before;
            for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
            {
                decimal now = line.Baseline[month - 1];
                TypedAmount? amount = line.TypedAmounts.FirstOrDefault(amount => amount.Month == month);
                if (before is not null && now != before)
                {
                    DateOnly first = new(year.Year, month, 1);
                    if (amount is not null && amount.Amount != typed)
                    {
                        yield return new LineChange(first, amount);
                    }

                    foreach (KnownChange change in line.KnownChanges.Where(change => change.Month == month))
                    {
                        yield return new LineChange(first, change);
                    }
                }

                typed = amount?.Amount ?? typed;
                before = now;
            }
        }
    }

    // The same months count as in the line's story. A fixed line is told by its latest month there, and any other by its average
    private static LineLevel? LevelIn(HouseholdHistory history, IReadOnlyList<(HistoryYear Year, HistoryLine Line)> chain)
    {
        (HistoryYear? year, HistoryLine? line) = chain.LastOrDefault(then => history.CoveredMonths(then.Year.Year).Count > 0);
        if (year is null || line is null)
        {
            return null;
        }

        CostHistory costs = new YearInView(history, year, inflation: null).Follow(line).Costs;
        IReadOnlyList<(CostMonth Now, CostMonth Before)> comparable = costs.Comparable(year.Year);
        IReadOnlyList<CostMonth> months = comparable.Count > 0 ? [.. comparable.Select(month => month.Now)] : costs.In(year.Year);
        if (months.Count == 0)
        {
            return null;
        }

        return line.Type == LineType.Fixed
            ? new LineLevel(year.Year, months[^1].Month.Month, months[^1].Amount, comparable.Count > 0 ? comparable[^1].Before.Amount : null)
            : new LineLevel(year.Year, Month: null, months.Average(month => month.Amount), comparable.Count > 0 ? comparable.Average(month => month.Before.Amount) : null);
    }
}
