using Menlo.Application.Insights;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// What stands out in a year, and what the household did with it.
/// </summary>
/// <param name="Year">The year.</param>
/// <param name="All">Every story, the largest effect first in each tab.</param>
/// <param name="PutAway">What was put away in the year.</param>
/// <param name="Suggestions">The open suggestions of the current year's budget, the newest first.</param>
/// <param name="Inflation">The inflation the stories are compared with, or <see langword="null"/> when none is known.</param>
public sealed record YearStories(
    HistoryYear Year,
    IReadOnlyList<Story> All,
    IReadOnlyList<PutAwayInsight> PutAway,
    IReadOnlyList<LineSuggestion> Suggestions,
    Inflation? Inflation)
{
    /// <summary>What keeps a story away, or <see langword="null"/> for one that shows.</summary>
    /// <param name="story">The story.</param>
    public PutAwayInsight? AwayBy(Story story) => PutAway.FirstOrDefault(insight => insight.Hides(Year.Year, story));
}

/// <summary>
/// A line over the years, with the inflation to compare it with.
/// </summary>
/// <param name="Line">The line.</param>
/// <param name="Inflation">The inflation, or <see langword="null"/> when none is known.</param>
public sealed record LineFigures(LineOverYears Line, Inflation? Inflation);

/// <summary>
/// Reads what Insights shows, and keeps what was put away.
/// </summary>
/// <param name="history">Reads the household's history.</param>
/// <param name="inflation">The inflation that counts on a day.</param>
/// <param name="putAway">What was put away.</param>
/// <param name="suggestions">Reads the open suggestions.</param>
public sealed class InsightsReader(HouseholdHistoryQuery history, IInflationRates inflation, PutAwayInsights putAway, LineSuggestionsQuery suggestions)
{
    /// <summary>Reads the household's history.</summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public Task<HouseholdHistory> HistoryAsync(CancellationToken cancellationToken) => history.ReadAsync(cancellationToken);

    /// <summary>Finds what stands out in a year.</summary>
    /// <param name="found">The household's history.</param>
    /// <param name="year">A year with a covered month.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<YearStories> StoriesAsync(HouseholdHistory found, HistoryYear year, CancellationToken cancellationToken)
    {
        Inflation? counts = await inflation.OnAsync(found.LastCoveredDay(year.Year), cancellationToken);

        return new YearStories(
            year,
            InsightFinder.Find(found, counts, year.Year),
            await putAway.OfYearAsync(year.Year, cancellationToken),
            await suggestions.OfYearAsync(found.CurrentMonth.Year, cancellationToken),
            counts);
    }

    /// <summary>Follows a line through every year it has.</summary>
    /// <param name="found">The household's history.</param>
    /// <param name="line">The line of any year.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The line with the inflation to compare it with, or <see langword="null"/> when no year has it.</returns>
    public async Task<LineFigures?> LineAsync(HouseholdHistory found, LineId line, CancellationToken cancellationToken) =>
        LineOverYears.Of(found, line) is { } years
            ? new LineFigures(years, years.Level is { } level ? await inflation.OnAsync(found.LastCoveredDay(level.Year), cancellationToken) : null)
            : null;

    /// <summary>Puts a story away, or brings it back, and reads what is away now.</summary>
    /// <param name="stories">What stands out in the year.</param>
    /// <param name="story">One of its stories.</param>
    /// <param name="away">Whether to put it away.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task<YearStories> ChangeAsync(YearStories stories, Story story, bool away, CancellationToken cancellationToken)
    {
        int year = stories.Year.Year;
        await (away ? putAway.PutAwayAsync(year, story, cancellationToken) : putAway.BringBackAsync(year, story.Key, cancellationToken));

        return stories with { PutAway = await putAway.OfYearAsync(year, cancellationToken) };
    }
}
