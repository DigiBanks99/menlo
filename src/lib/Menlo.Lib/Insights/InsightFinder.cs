using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// Finds what is worth telling the household about a year: what changed, what keeps going wrong, and what goes well.
/// </summary>
public static class InsightFinder
{
    // Kinds that say when a cost goes over its plan, so it is no surprise
    private static readonly InsightKind[] Patterns = [InsightKind.Climbing, InsightKind.Jump, InsightKind.EveryYearAgain];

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

        YearInView view = new(history, chosen, inflation);
        List<LineHistory> lines = [.. chosen.Lines.Select(view.Follow)];

        return StoryBuilder.Build(Findings(view, lines), view, lines.ToDictionary(line => line.Line.Id, line => line.FirstId));
    }

    private static List<Finding> Findings(YearInView view, IReadOnlyList<LineHistory> lines)
    {
        List<Finding> findings = [.. lines.Where(line => line.Line.Direction == LineDirection.Expense).SelectMany(line => OnCost(line, view))];

        // A category is only told about when none of its lines says it already, and all costs when no category does
        HashSet<CategoryId> rose = [.. findings.Where(IsRise).Select(finding => finding.Line!.CategoryId)];
        List<Finding> categories =
        [
            .. view.Budget.Categories
                .Where(category => !rose.Contains(category.Id) && view.CostLines.Any(line => line.CategoryId == category.Id))
                .Select(category => RiseRules.Of(view.Follow(category), view))
                .OfType<Finding>()
        ];
        findings.AddRange(categories);

        CostHistory all = view.FollowAllCosts();
        if (rose.Count == 0 && categories.Count == 0 && RiseRules.Of(all, view) is { } rise)
        {
            findings.Add(rise);
        }

        if (HouseholdRules.CostsOutgrowIncome(all, view) is { } outgrown)
        {
            findings.Add(outgrown);
        }

        findings.AddRange(HouseholdRules.NoLineForIt(view));
        findings.AddRange(PlanRules.IncomeBelowPlan(view));

        HashSet<LineId> told = [.. findings.Select(finding => finding.Line?.Id).OfType<LineId>()];
        HashSet<UserId> below = [.. findings.Where(finding => finding.Kind == InsightKind.IncomeBelowPlan).Select(finding => finding.Member).OfType<UserId>()];
        findings.AddRange(lines
            .Where(line => !told.Contains(line.Line.Id) && !line.Line.PlannedByMember.Keys.Any(below.Contains))
            .Select(line => PlanRules.GoingWell(line, view))
            .OfType<Finding>());

        return findings;
    }

    private static IEnumerable<Finding> OnCost(LineHistory line, YearInView view)
    {
        List<Finding> found =
        [
            .. new[]
            {
                RiseRules.Of(line, view),
                PlanRules.EveryYearAgain(line, view),
                PlanRules.AlwaysWrong(line, view),
                PlanRules.HabitDiffers(line, view)
            }.OfType<Finding>()
        ];

        if (!found.Any(finding => Patterns.Contains(finding.Kind)) && PlanRules.Hurts(line, view) is { } hurts)
        {
            found.Add(hurts);
        }

        return found;
    }

    private static bool IsRise(Finding finding) => finding.Kind is InsightKind.AboveInflation or InsightKind.Climbing or InsightKind.Jump;
}
