using Menlo.Lib.Budget;
using Menlo.Lib.Insights;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;
using Finding = Menlo.Lib.Insights.Finding;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The stories of a year, in three tabs.
/// </summary>
/// <param name="Tabs">The tabs.</param>
/// <param name="Open">The open tab.</param>
/// <param name="Shown">The stories of the open tab, the largest effect first.</param>
/// <param name="Query">The page's state, with the open tab in it.</param>
/// <param name="EmptyTitle">What to say when the open tab is empty.</param>
/// <param name="EmptyMessage">What Insights needs to say more, or <see langword="null"/> when another tab has stories.</param>
/// <param name="Inflation">Which inflation the year is compared with, when it isn't its own, or <see langword="null"/>.</param>
/// <param name="NeedsInflation">Whether there is no inflation at all.</param>
public sealed record InsightsStories(
    IReadOnlyList<MnlStoryTab> Tabs,
    MnlStoryTab Open,
    IReadOnlyList<MnlStory> Shown,
    InsightsQuery Query,
    string EmptyTitle,
    string? EmptyMessage,
    string? Inflation,
    bool NeedsInflation)
{
    private static readonly (StoryTab Tab, string Name, MnlIconName Icon, MnlTone Tone)[] Kinds =
    [
        (StoryTab.WorthThinkingAbout, "Worth thinking about", MnlIconName.Lightbulb, MnlTone.Warning),
        (StoryTab.KeepAnEyeOnIt, "Keep an eye on it", MnlIconName.Eye, MnlTone.Info),
        (StoryTab.GoingWell, "Going well", MnlIconName.Check, MnlTone.Success)
    ];

    /// <summary>
    /// The stories of a year. When no tab is chosen, the first one that has something opens.
    /// </summary>
    /// <param name="stories">The stories, the largest effect first.</param>
    /// <param name="inflation">The inflation they are compared with, or <see langword="null"/> when none is known.</param>
    /// <param name="isOver">Whether the year is over.</param>
    /// <param name="query">The page's state, with the year that is shown.</param>
    public static InsightsStories Of(IReadOnlyList<Story> stories, Inflation? inflation, bool isOver, InsightsQuery query)
    {
        StoryTab open = query.Tab ?? (stories.Count == 0 ? Kinds[0].Tab : stories.Min(story => story.Tab));
        List<MnlStoryTab> tabs =
        [
            .. Kinds.Select(kind => new MnlStoryTab(
                InsightsQuery.KeyOf(kind.Tab),
                kind.Name,
                stories.Count(story => story.Tab == kind.Tab),
                kind.Icon,
                kind.Tone,
                new InsightsQuery(query.Year, kind.Tab).Url()))
        ];
        int year = query.Year.GetValueOrDefault();

        return new InsightsStories(
            tabs,
            tabs.Single(tab => tab.Key == InsightsQuery.KeyOf(open)),
            [.. stories.Where(story => story.Tab == open).Select(story => Written(story, isOver ? $"in {Text(year)}" : "so far this year"))],
            query with { Tab = open },
            stories.Count == 0 ? "Nothing stands out yet" : "Nothing here",
            stories.Count == 0
                ? $"Insights says what goes well after {InsightRules.GoingWellMonths} covered months. To see which prices rise, it needs the same months of two years."
                : null,
            inflation is null
                ? "Costs aren't compared with inflation, because Menlo doesn't have a figure for it."
                : inflation.CountsFrom.Year < year ? $"Compared with inflation of {Text(inflation.CountsFrom.Year)}." : null,
            inflation is null);
    }

    private static MnlStory Written(Story story, string when)
    {
        Finding first = story.Findings[0];
        decimal largest = story.Text.Parts.Select(part => part.Amount).DefaultIfEmpty().Max();
        bool isOnPlan = first.Band == VarianceBand.OnPlan;

        return new MnlStory(IconOf(first.Kind), story.Text.Title, story.Text.Sentence)
        {
            Effect = isOnPlan ? null : new MnlFigure(WhenOf(first, when), MoneyFormat.WholeRand(story.Effect)),
            Parts = [.. story.Text.Parts.Select(part => new MnlStoryPart(
                part.Name,
                MoneyFormat.WholeRand(part.Amount) + (part.IsAMonth ? " a month" : string.Empty),
                part.Amount / largest * 100m))],
            Meaning = story.Text.Meaning,
            Others = story.Text.Others,
            Options =
            [
                .. story.Text.Options.Select(option => new MnlFigure(
                    option.Text,
                    option.SavesAYear is { } saves ? $"saves about {MoneyFormat.WholeRand(saves)} a year" : string.Empty))
            ]
        };
    }

    // What the effect of the largest finding was counted over
    private static string WhenOf(Finding finding, string year) => finding switch
    {
        { CompleteYear: { } complete } => $"in {Text(complete)}",
        { Kind: InsightKind.CannotBeCutButHurts } => $"in {InsightRules.HurtingMonths} months",
        _ => year
    };

    private static MnlIconName IconOf(InsightKind kind) => kind switch
    {
        InsightKind.AboveInflation => MnlIconName.ArrowUpRight,
        InsightKind.Climbing => MnlIconName.TrendingUp,
        InsightKind.Jump => MnlIconName.Zap,
        InsightKind.EveryYearAgain => MnlIconName.Calendar,
        InsightKind.PlanIsAlwaysWrong => MnlIconName.Pencil,
        InsightKind.NoLineForIt => MnlIconName.Receipt,
        InsightKind.CostsOutgrowIncome => MnlIconName.Wallet,
        InsightKind.CannotBeCutButHurts => MnlIconName.TriangleAlert,
        InsightKind.PlanAndHabitDiffer => MnlIconName.ListChecks,
        InsightKind.IncomeBelowPlan => MnlIconName.ArrowDownRight,
        InsightKind.GoingWell => MnlIconName.CircleCheck,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind has no icon.")
    };

    private static string Text(int year) => year.ToString(CultureInfo.InvariantCulture);
}
