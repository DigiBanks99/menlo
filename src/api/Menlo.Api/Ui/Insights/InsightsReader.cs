using Menlo.Api.Insights;
using Menlo.Application.Insights;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// What stands out in a year, and what the household did with it.
/// </summary>
/// <param name="Year">The year.</param>
/// <param name="Result">How it went and every story, as kept or, when nothing is kept, as worked out just now.</param>
/// <param name="PutAway">What was put away in the year.</param>
/// <param name="Suggestions">The open suggestions of the current year's budget, the newest first.</param>
public sealed record YearStories(
    HistoryYear Year,
    YearResult Result,
    IReadOnlyList<PutAwayInsight> PutAway,
    IReadOnlyList<LineSuggestion> Suggestions)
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
/// The year that Insights shows, and how every year went.
/// </summary>
/// <param name="Stories">What stands out in the year.</param>
/// <param name="Verdicts">How each year with a covered month went, the oldest first.</param>
/// <param name="Run">When the year was worked out.</param>
public sealed record ShownYear(YearStories Stories, IReadOnlyList<YearVerdict> Verdicts, InsightsRunModel Run);

/// <summary>
/// Reads what Insights shows, and keeps what was put away.
/// </summary>
/// <param name="history">Reads the household's history.</param>
/// <param name="inflation">The inflation that counts on a day.</param>
/// <param name="putAway">What was put away.</param>
/// <param name="suggestions">Reads the open suggestions.</param>
/// <param name="kept">What the runs worked out.</param>
/// <param name="runs">Whether a run is going.</param>
/// <param name="time">Says what today is.</param>
public sealed class InsightsReader(
    HouseholdHistoryQuery history,
    IInflationRates inflation,
    PutAwayInsights putAway,
    LineSuggestionsQuery suggestions,
    KeptInsights kept,
    InsightsRuns runs,
    TimeProvider time)
{
    /// <summary>Reads the household's history.</summary>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public Task<HouseholdHistory> HistoryAsync(CancellationToken cancellationToken) => history.ReadAsync(cancellationToken);

    /// <summary>Reads a year to show.</summary>
    /// <param name="found">The household's history.</param>
    /// <param name="year">A year with a covered month.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<ShownYear> ShowAsync(HouseholdHistory found, HistoryYear year, CancellationToken cancellationToken)
    {
        // Asked before what is kept, so that a run which ends in between is still seen as going and the page asks again
        InsightsRunModel run = await RunAsync(year.Year, cancellationToken);
        IReadOnlyDictionary<int, YearInsights> results = await kept.AllAsync(cancellationToken);

        return new ShownYear(
            await StoriesAsync(found, year, results.GetValueOrDefault(year.Year)?.Result, cancellationToken),
            [.. found.CoveredYears.Select(covered => results.GetValueOrDefault(covered.Year)?.Result?.Verdict ?? YearVerdict.Of(found, covered))],
            run);
    }

    /// <summary>Reads how a year stands: whether a run is going, or when it was worked out.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<InsightsRunModel> RunAsync(int year, CancellationToken cancellationToken)
    {
        bool isGoing = runs.IsGoing;
        return InsightsRunModel.Of(year, isGoing, await kept.StateAsync(year, cancellationToken), time.GetUtcNow());
    }

    /// <summary>Reads what stands out in a year.</summary>
    /// <param name="found">The household's history.</param>
    /// <param name="year">A year with a covered month.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public async Task<YearStories> StoriesAsync(HouseholdHistory found, HistoryYear year, CancellationToken cancellationToken) =>
        await StoriesAsync(found, year, (await kept.AllAsync(cancellationToken)).GetValueOrDefault(year.Year)?.Result, cancellationToken);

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

    private async Task<YearStories> StoriesAsync(HouseholdHistory found, HistoryYear year, YearResult? result, CancellationToken cancellationToken) => new(
        year,
        result ?? YearResult.Of(found, year, await inflation.OnAsync(found.LastCoveredDay(year.Year), cancellationToken)),
        await putAway.OfYearAsync(year.Year, cancellationToken),
        await suggestions.OfYearAsync(found.CurrentMonth.Year, cancellationToken));
}
