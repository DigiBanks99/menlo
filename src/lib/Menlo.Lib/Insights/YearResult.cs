namespace Menlo.Lib.Insights;

/// <summary>
/// Everything Insights works out about a year: how it went and what stands out in it.
/// </summary>
/// <param name="Verdict">How it went against its plan.</param>
/// <param name="Stories">What stands out, the largest effect first in each tab.</param>
/// <param name="Inflation">The inflation the stories are compared with, or <see langword="null"/> when none is known.</param>
public sealed record YearResult(YearVerdict Verdict, IReadOnlyList<Story> Stories, Inflation? Inflation)
{
    /// <summary>
    /// Works out a year.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="year">A year of it with a covered month.</param>
    /// <param name="inflation">The inflation that counts for the year, or <see langword="null"/> when none is known.</param>
    public static YearResult Of(HouseholdHistory history, HistoryYear year, Inflation? inflation)
    {
        ArgumentNullException.ThrowIfNull(year);

        return new YearResult(YearVerdict.Of(history, year), InsightFinder.Find(history, inflation, year.Year), inflation);
    }
}
