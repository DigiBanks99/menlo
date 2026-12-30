using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Insights;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The view model of Insights: the chosen year, or nothing to show yet.
/// </summary>
/// <param name="Year">The chosen year, or <see langword="null"/> while no month is covered.</param>
/// <param name="Years">Chooses the year, or <see langword="null"/> while no month is covered.</param>
/// <param name="Stories">The year's stories, or <see langword="null"/> while no month is covered.</param>
public sealed record InsightsPageModel(InsightsYearModel? Year, InsightsYears? Years, InsightsStories? Stories)
{
    /// <summary>
    /// The year to show: the chosen one, or this year, or else the latest year with a covered month.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="query">The page's state.</param>
    /// <returns>The year, or <see langword="null"/> while no month is covered.</returns>
    public static HistoryYear? YearOf(HouseholdHistory history, InsightsQuery query)
    {
        IReadOnlyList<HistoryYear> covered = history.CoveredYears;
        return covered.FirstOrDefault(year => year.Year == query.Year)
            ?? covered.FirstOrDefault(year => year.Year == history.CurrentMonth.Year)
            ?? covered.LastOrDefault();
    }

    /// <summary>
    /// Insights for a year.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="chosen">The year to show, from <see cref="YearOf"/>.</param>
    /// <param name="inflation">The inflation that counts for it, or <see langword="null"/> when none is known.</param>
    /// <param name="members">The members, who name the accounts a month waits for.</param>
    /// <param name="query">The page's state.</param>
    /// <param name="picked">Whether the year was just chosen in the picker.</param>
    public static InsightsPageModel Of(
        HouseholdHistory history,
        HistoryYear? chosen,
        Inflation? inflation,
        IReadOnlyList<MemberDto> members,
        InsightsQuery query,
        bool picked)
    {
        if (chosen is null)
        {
            return new InsightsPageModel(null, null, null);
        }

        List<YearVerdict> verdicts = [.. history.CoveredYears.Select(year => YearVerdict.Of(history, year))];
        YearVerdict verdict = verdicts.Single(verdict => verdict.Year == chosen.Year);

        return new InsightsPageModel(
            InsightsYearModel.Of(verdict, [.. history.Waiting(chosen).SelectMany(waiting => InsightsPresentation.Waiting(waiting, members))]),
            InsightsYears.Of(verdicts, chosen.Year, picked),
            InsightsStories.Of(InsightFinder.Find(history, inflation, chosen.Year), inflation, verdict.IsOver, query with { Year = chosen.Year }));
    }
}

/// <summary>
/// How a year is going or went.
/// </summary>
/// <param name="Months">The months it is based on, such as "January to September".</param>
/// <param name="Waiting">Which months wait for which statements, in sentences.</param>
/// <param name="Question">What the banner answers.</param>
/// <param name="Title">The conclusion.</param>
/// <param name="Reasons">The judgement and what explains it, in sentences.</param>
/// <param name="Tone">The judgement's colour.</param>
/// <param name="Recorded">The recorded net.</param>
/// <param name="Planned">The planned net.</param>
/// <param name="Effects">The largest effects on the net.</param>
public sealed record InsightsYearModel(
    string Months,
    IReadOnlyList<string> Waiting,
    string Question,
    string Title,
    string Reasons,
    MnlTone Tone,
    string Recorded,
    string Planned,
    IReadOnlyList<MnlFigure> Effects)
{
    /// <summary>How many effects are listed.</summary>
    public const int EffectsShown = 4;

    /// <summary>Puts a verdict in words, colours and whole rands.</summary>
    /// <param name="verdict">The year's verdict.</param>
    /// <param name="waiting">Which months wait for which statements.</param>
    public static InsightsYearModel Of(YearVerdict verdict, IReadOnlyList<string> waiting)
    {
        PlanJudgement judgement = PlanJudgement.Of(verdict.Band);

        return new InsightsYearModel(
            InsightsPresentation.Months(verdict.Months),
            waiting,
            verdict.IsOver ? $"How did we do in {verdict.Year.ToString(CultureInfo.InvariantCulture)}?" : "How are we doing this year?",
            InsightsPresentation.Title(verdict),
            InsightsPresentation.Reasons(verdict, judgement),
            judgement.Tone,
            MoneyFormat.WholeRand(verdict.Recorded),
            MoneyFormat.WholeRand(verdict.Planned),
            [
                .. verdict.Effects.Take(EffectsShown).Select(effect => new MnlFigure(
                    effect.Name,
                    MoneyFormat.WholeRand(effect.Amount),
                    judgement.ToneOf(effect.Amount, verdict.Difference)))
            ]);
    }
}

/// <summary>
/// A year that can be chosen.
/// </summary>
/// <param name="Name">The year.</param>
/// <param name="Judgement">Its judgement.</param>
/// <param name="Url">The address of Insights showing it.</param>
public sealed record InsightsYear(string Name, PlanJudgement Judgement, string Url);

/// <summary>
/// Chooses the year: side by side while that fits on a phone, and a picker for more.
/// </summary>
/// <param name="All">The years, the oldest first.</param>
/// <param name="Current">The year that is shown.</param>
/// <param name="TakesFocus">Whether the picker's button takes focus.</param>
public sealed record InsightsYears(IReadOnlyList<InsightsYear> All, InsightsYear Current, bool TakesFocus)
{
    /// <summary>How many years fit beside each other on a phone.</summary>
    public const int SideBySide = 4;

    /// <summary>Whether there are too many years to put side by side.</summary>
    public bool IsPicker => All.Count > SideBySide;

    /// <summary>The years as segments.</summary>
    public IReadOnlyList<MnlSegment> Segments =>
        [.. All.Select(year => new MnlSegment(year.Name, year.Name, year.Url, year.Judgement.Tone, year.Judgement.Text))];

    /// <summary>The years of the verdicts.</summary>
    /// <param name="verdicts">Every year with a covered month.</param>
    /// <param name="chosen">The year that is shown.</param>
    /// <param name="takesFocus">Whether the picker's button takes focus.</param>
    public static InsightsYears Of(IReadOnlyList<YearVerdict> verdicts, int chosen, bool takesFocus)
    {
        List<InsightsYear> years =
        [
            .. verdicts.Select(verdict => new InsightsYear(
                NameOf(verdict.Year),
                PlanJudgement.Of(verdict.Band),
                new InsightsQuery(verdict.Year).Url()))
        ];

        return new InsightsYears(years, years.Single(year => year.Name == NameOf(chosen)), takesFocus);
    }

    private static string NameOf(int year) => year.ToString(CultureInfo.InvariantCulture);
}
