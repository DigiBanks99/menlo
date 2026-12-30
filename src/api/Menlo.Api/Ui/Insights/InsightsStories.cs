using Menlo.Api.Ui.Budgets;
using Menlo.Application.Insights;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;
using System.Text.Json;
using Finding = Menlo.Lib.Insights.Finding;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The stories of a year, in three tabs.
/// </summary>
/// <param name="Tabs">The tabs.</param>
/// <param name="Open">The open tab.</param>
/// <param name="Shown">The stories of the open tab, the largest effect first.</param>
/// <param name="PutAway">The stories of the open tab that were put away.</param>
/// <param name="Query">The page's state, with the open tab in it.</param>
/// <param name="EmptyTitle">What to say when the open tab is empty.</param>
/// <param name="EmptyMessage">Why it is empty, or <see langword="null"/> when another tab has stories.</param>
/// <param name="Inflation">Which inflation the year is compared with, when it isn't its own, or <see langword="null"/>.</param>
/// <param name="NeedsInflation">Whether there is no inflation at all.</param>
public sealed record InsightsStories(
    IReadOnlyList<MnlStoryTab> Tabs,
    MnlStoryTab Open,
    IReadOnlyList<MnlStory> Shown,
    IReadOnlyList<MnlStory> PutAway,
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

    /// <summary>Whether the stories in the open tab can be put away.</summary>
    public bool CanPutAway => Query.Tab != StoryTab.GoingWell;

    /// <summary>Whether the panel's title takes focus, because the button that had it is gone.</summary>
    public bool FocusTitle { get; init; }

    /// <summary>Offers to bring back the story that was just put away, or <see langword="null"/>.</summary>
    public InsightsUndo? Undo { get; init; }

    /// <summary>
    /// The stories of a year. When no tab is chosen, the first one that has something opens.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="stories">What stands out in the year.</param>
    /// <param name="query">The page's state.</param>
    public static InsightsStories Of(HouseholdHistory history, YearStories stories, InsightsQuery query)
    {
        int year = stories.Year.Year;
        List<Story> shown = [.. stories.Result.Stories.Where(story => stories.AwayBy(story) is null)];
        StoryTab open = query.Tab ?? (shown.Count == 0 ? Kinds[0].Tab : shown.Min(story => story.Tab));
        List<MnlStoryTab> tabs =
        [
            .. Kinds.Select(kind => new MnlStoryTab(
                InsightsQuery.KeyOf(kind.Tab),
                kind.Name,
                shown.Count(story => story.Tab == kind.Tab),
                kind.Icon,
                kind.Tone,
                new InsightsQuery(year, kind.Tab).Url()))
        ];
        string when = stories.Result.Verdict.IsOver ? $"in {Text(year)}" : "so far this year";
        List<MnlStory> away =
        [
            .. stories.Result.Stories
                .Where(story => story.Tab == open)
                .Select(story => (Story: story, Away: stories.AwayBy(story)))
                .Where(story => story.Away is not null)
                .Select(story => new MnlStory(IconOf(story.Story), story.Story.Text.Title, PutAwayBy(story.Away!, history)) { Key = story.Story.Key })
        ];

        return new InsightsStories(
            tabs,
            tabs.Single(tab => tab.Key == InsightsQuery.KeyOf(open)),
            [
                .. shown.Where(story => story.Tab == open).Select((story, index) => Written(story, when, SuggestionFor(story, stories.Suggestions, history)) with
                {
                    More = MoreAbout(story, year, query.All ? query with { Year = year, Tab = open, Item = 1 } : new InsightsQuery(year, open, index + 1))
                })
            ],
            away,
            query with { Year = year, Tab = open },
            stories.Result.Stories.Count == 0 ? "Nothing stands out yet" : away.Count > 0 ? "Nothing left here" : "Nothing here",
            stories.Result.Stories.Count == 0
                ? $"Insights says what goes well after {InsightRules.GoingWellMonths} covered months. To see which prices rise, it needs the same months of two years."
                : away.Count switch
                {
                    0 => null,
                    1 => "The only story was put away.",
                    var count => $"All {Text(count)} stories were put away."
                },
            stories.Result.Inflation is null
                ? "Costs aren't compared with inflation, because Menlo doesn't have a figure for it."
                : stories.Result.Inflation.CountsFrom.Year < year ? $"Compared with inflation of {Text(stories.Result.Inflation.CountsFrom.Year)}." : null,
            stories.Result.Inflation is null);
    }

    private static string PutAwayBy(PutAwayInsight away, HouseholdHistory history)
    {
        string who = away.PutAwayBy is { } member && history.Members.TryGetValue(member, out string? name) ? $" by {name}" : string.Empty;
        string when = away.PutAwayAt is { } at
            ? $" on {BudgetCalendar.Today(at).ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}"
            : string.Empty;
        return $"Put away{who}{when}.";
    }

    // The newest suggestion about any line of the story. It is about this year's line, and the story may be of a year before.
    private static MnlStoryLink? SuggestionFor(Story story, IReadOnlyList<LineSuggestion> suggestions, HouseholdHistory history)
    {
        HashSet<LineId> lines = [.. story.Findings.Select(finding => finding.Line).OfType<HistoryLine>().Select(line => FirstOf(line.Id))];

        return suggestions.FirstOrDefault(suggestion => lines.Contains(FirstOf(suggestion.Line))) is { } newest
            ? new MnlStoryLink("There is a suggestion for this line", BudgetLinks.Proposal(history.CurrentMonth.Year, newest.Suggestion.Value))
            : null;

        LineId FirstOf(LineId line) => history.Follow(line) is [var first, ..] ? first.Line.Id : line;
    }

    // Only what a line or a category costs has figures of its own
    private static MnlStoryLink MoreAbout(Story story, int year, InsightsQuery from) => story.Line is { } line
        ? new MnlStoryLink("See the figures", LineFiguresLink.To(line.Id, from.Url()))
        : new MnlStoryLink($"See the budget of {Text(year)}", new BudgetQuery(year).Url());

    private static MnlStory Written(Story story, string when, MnlStoryLink? suggestion)
    {
        Finding first = story.Findings[0];
        decimal largest = story.Text.Parts.Select(part => part.Amount).DefaultIfEmpty().Max();
        bool isOnPlan = first.Band == VarianceBand.OnPlan;

        return new MnlStory(IconOf(story), story.Text.Title, story.Text.Sentence)
        {
            Label = story.IsNoticed ? "Menlo noticed" : null,
            Effect = isOnPlan || story.IsNoticed ? null : new MnlFigure(WhenOf(first, when), MoneyFormat.WholeRand(story.Effect)),
            Parts = [.. story.Text.Parts.Select(part => new MnlStoryPart(
                part.Name,
                MoneyFormat.WholeRand(part.Amount) + (part.IsAMonth ? " a month" : string.Empty),
                part.Amount / largest * 100m))],
            Meaning = story.Text.Meaning,
            PossibleReasons = story.Text.PossibleCauses,
            Others = story.Text.Others,
            Key = story.Key,
            Link = suggestion,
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

    private static MnlIconName IconOf(Story story) => story.IsNoticed ? MnlIconName.Lightbulb : IconOf(story.Findings[0].Kind);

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

/// <summary>
/// Offers to bring back a story that was just put away.
/// </summary>
/// <param name="Action">The address that brings it back.</param>
/// <param name="Key">The story's key.</param>
public sealed record InsightsUndo(string Action, string Key)
{
    /// <summary>What the toast says.</summary>
    public const string PutAway = "Put away for everyone.";

    /// <summary>The attributes of the button. It isn't in a form, because it goes away when it is pressed.</summary>
    public IReadOnlyDictionary<string, object> Attributes => new Dictionary<string, object>(InsightsRegion.Send(Action))
    {
        ["hx-vals"] = JsonSerializer.Serialize(new Dictionary<string, string> { ["key"] = Key })
    };
}
