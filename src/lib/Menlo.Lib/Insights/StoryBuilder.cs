using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// Joins findings that belong together into stories.
/// </summary>
internal static class StoryBuilder
{
    // Kinds that are one story when more than one is left on its own
    private static readonly InsightKind[] Alike = [InsightKind.PlanIsAlwaysWrong, InsightKind.IncomeBelowPlan];

    /// <summary>
    /// Joins what is about the same thing, then what is about the same category, then what is left of the same kind. A
    /// finding is in one story, and what goes well isn't joined.
    /// </summary>
    /// <param name="findings">What was found.</param>
    /// <param name="view">The year it was found in.</param>
    /// <param name="firstIds">The first ID of each line, from the year it was added in.</param>
    /// <returns>The stories by tab, the largest effect first.</returns>
    public static IReadOnlyList<Story> Build(IReadOnlyList<Finding> findings, YearInView view, IReadOnlyDictionary<LineId, LineId> firstIds)
    {
        Dictionary<CategoryId, string> categories = view.Budget.Categories.ToDictionary(category => category.Id, category => category.FullName);

        // Everything about one thing is in its category, so joining by category joins that too
        List<(string Key, IReadOnlyList<Finding> Findings)> joined =
        [
            .. findings
                .Where(finding => finding.Kind != InsightKind.GoingWell)
                .GroupBy(finding => finding.About.CategoryId is { } category ? categories[category] : KeyOf(finding.About))
                .Select(group => (group.Select(finding => KeyOf(finding.About)).Distinct().ToList() is [var only] ? only : group.Key, LargestFirst(group)))
        ];

        foreach (InsightKind kind in Alike)
        {
            List<(string Key, IReadOnlyList<Finding> Findings)> left = [.. joined.Where(story => story.Findings is [var only] && only.Kind == kind)];
            if (left.Count > 1)
            {
                joined.RemoveAll(left.Contains);
                joined.Add((kind.ToString(), LargestFirst(left.SelectMany(story => story.Findings))));
            }
        }

        joined.AddRange(findings
            .Where(finding => finding.Kind == InsightKind.GoingWell)
            .Select(finding => (KeyOf(finding.About), LargestFirst([finding]))));

        decimal worthThinkingAbout = InsightRules.ThinkingShareOfIncome
            * view.Covered.Where(month => month.Year == view.Year).Sum(month => YearInView.IncomeIn(view.Budget, view.Budget.Recorded.Household, month.Month));
        bool isOver = view.Year < view.History.CurrentMonth.Year;

        return
        [
            .. joined
                .Select(story => new Story(
                    story.Key,
                    TabOf(story.Findings[0], worthThinkingAbout),
                    story.Findings[0].Effect,
                    story.Findings,
                    StoryText.Of(story.Findings, view.Year, isOver, view.History.Members))
                {
                    Line = LineOf(story.Findings, view)
                })
                .OrderBy(story => story.Tab)
                .ThenByDescending(story => story.Effect)
                .ThenBy(story => story.Findings[0].About.Name, StringComparer.OrdinalIgnoreCase)
        ];

        string KeyOf(InsightSubject about) => about switch
        {
            HistoryLine line => firstIds[line.Id].Value.ToString(),
            HistoryCategory category => category.FullName,
            Merchant merchant => $"merchant:{merchant.Key}",
            MemberIncome income => $"income:{income.Member.Value}",
            AllCosts => "all-costs"
        };
    }

    private static IReadOnlyList<Finding> LargestFirst(IEnumerable<Finding> findings) =>
        [.. findings.OrderByDescending(finding => finding.Effect).ThenBy(finding => finding.About.Name, StringComparer.OrdinalIgnoreCase)];

    // A category that rises without one of its lines standing out has the line that rose most
    private static HistoryLine? LineOf(IReadOnlyList<Finding> findings, YearInView view) =>
        findings.Select(finding => finding.Line).FirstOrDefault(line => line is not null)
        ?? findings
            .Select(finding => finding.About is HistoryCategory category ? category.Id : (CategoryId?)null)
            .Where(category => category is not null)
            .SelectMany(category => view.CostLines.Where(line => line.CategoryId == category))
            .MaxBy(line => view.Follow(line).Costs.Comparable(view.Year).Sum(month => month.Now.Amount - month.Before.Amount));

    private static StoryTab TabOf(Finding largest, decimal worthThinkingAbout) => largest switch
    {
        { Kind: InsightKind.GoingWell } => StoryTab.GoingWell,
        _ when largest.Effect >= worthThinkingAbout => StoryTab.WorthThinkingAbout,
        _ => StoryTab.KeepAnEyeOnIt
    };
}
