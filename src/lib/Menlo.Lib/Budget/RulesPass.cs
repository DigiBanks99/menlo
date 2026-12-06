using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Budget;

/// <summary>
/// The first pass of the agent: rules judge every line of a year and say what they found. It needs no model, and it
/// reads the same judgements the month table shows. Nothing in it is stored: the findings depend on the current month,
/// so they are worked out on every run.
/// </summary>
public static class RulesPass
{
    /// <summary>
    /// Finds what is worth the agent's attention in a year. A line is left out while an unsorted split covers its
    /// category, because it isn't judged until it is sorted, and nothing is found in a year that hasn't begun. Each
    /// line has at most one finding for each trigger.
    /// </summary>
    /// <param name="year">The budget's calendar year.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="lines">The budget's lines, with their planned amounts.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <returns>The findings, in the order of the lines.</returns>
    public static IReadOnlyList<Finding> Run(int year, DateOnly currentMonth, IReadOnlyCollection<Line> lines, Actuals actuals)
    {
        int completedMonths = CompletedMonths(year, currentMonth);
        if (completedMonths == 0)
        {
            return [];
        }

        // The current month isn't judged until it ends, but it can still be covered by an unsorted split
        int throughMonth = Math.Min(completedMonths + 1, PlanCalculator.MonthsInYear);
        List<Finding> findings = [];
        foreach (Line line in lines)
        {
            if (Enumerable.Range(1, throughMonth).Any(m => actuals.UnsortedFor(line.CategoryId, m) is not null))
            {
                continue;
            }

            decimal[] planned = new decimal[PlanCalculator.MonthsInYear];
            foreach (PlannedAmount amount in line.PlannedAmounts)
            {
                planned[amount.Month - 1] = amount.Amount.Amount;
            }

            decimal?[] recorded =
            [
                .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                    .Select(m => m <= completedMonths ? actuals.ForLine(line.Id, m) : null)
            ];

            Finding? finding = line.LineType switch
            {
                LineType.Variable => VariableFinding(line, planned, recorded, completedMonths),
                LineType.Provision => ProvisionFinding(line, planned, recorded, completedMonths),
                _ => null
            };
            if (finding is not null)
            {
                findings.Add(finding);
            }

            if (line.LineType == LineType.Fixed && FixedFinding(line, planned, recorded, completedMonths) is { } changed)
            {
                findings.Add(changed);
            }

            if (line.LineType == LineType.Event && EventFinding(line, planned, recorded, completedMonths) is { } missed)
            {
                findings.Add(missed);
            }
        }

        return findings;
    }

    private static int CompletedMonths(int year, DateOnly currentMonth) =>
        year.CompareTo(currentMonth.Year) switch
        {
            < 0 => PlanCalculator.MonthsInYear,
            0 => currentMonth.Month - 1,
            _ => 0
        };

    // Over or under the allowance of the last three completed, recorded months
    private static Finding? VariableFinding(Line line, decimal[] planned, decimal?[] recorded, int completedMonths)
    {
        LineJudgement judgement = VariableAndProvisionJudge.JudgeVariable(line.Direction, planned, recorded, completedMonths);
        if (judgement.Band is VarianceBand.NotKnown or VarianceBand.OnPlan)
        {
            return null;
        }

        List<int> window =
        [
            .. Enumerable.Range(0, completedMonths)
                .Where(i => recorded[i] is not null)
                .TakeLast(VariableAndProvisionJudge.VariableWindow)
        ];
        decimal allowed = window.Sum(i => planned[i]);
        decimal actual = window.Sum(i => recorded[i]!.Value);
        bool over = actual > allowed;
        string months = window.Count == 1 ? "month" : $"{window.Count} months";
        string reason = $"{line.Name} came to {FixedAndEventJudge.FormatRand(actual)} over the last {months} against "
            + $"{FixedAndEventJudge.FormatRand(allowed)} allowed: {FixedAndEventJudge.FormatRand(Math.Abs(actual - allowed))} {(over ? "over" : "under")}.";

        return new Finding(
            line.Id,
            line.Name,
            line.Direction,
            over ? SuggestionTrigger.VariableOverTrend : SuggestionTrigger.VariableUnderTrend,
            judgement.Band,
            reason);
    }

    // Used more than its annual amount, by more than the on-plan band lets pass
    private static Finding? ProvisionFinding(Line line, decimal[] planned, decimal?[] recorded, int completedMonths)
    {
        LineJudgement judgement = VariableAndProvisionJudge.JudgeProvision(line.Direction, planned, recorded, completedMonths);
        if (judgement.Band is not (VarianceBand.Worse or VarianceBand.WellWorse))
        {
            return null;
        }

        decimal annual = planned.Sum();
        decimal used = recorded.Sum(r => r ?? 0m);
        string reason = $"{line.Name} has used {FixedAndEventJudge.FormatRand(used)} against its annual "
            + $"{FixedAndEventJudge.FormatRand(annual)}: {FixedAndEventJudge.FormatRand(used - annual)} over.";

        return new Finding(line.Id, line.Name, line.Direction, SuggestionTrigger.ProvisionOver, judgement.Band, reason);
    }

    // Paid at a new amount in the last two completed, recorded months: each off its plan, and within the on-plan
    // amount of each other
    private static Finding? FixedFinding(Line line, decimal[] planned, decimal?[] recorded, int completedMonths)
    {
        List<int> lastTwo =
        [
            .. Enumerable.Range(0, completedMonths)
                .Where(i => recorded[i] is not null)
                .TakeLast(2)
        ];
        if (lastTwo.Count < 2
            || Math.Abs(recorded[lastTwo[0]]!.Value - recorded[lastTwo[1]]!.Value) > VarianceBands.OnPlanAmount
            || lastTwo.Any(i => VarianceBands.Judge(line.Direction, planned[i], recorded[i]!.Value) == VarianceBand.OnPlan))
        {
            return null;
        }

        VarianceBand band = FixedAndEventJudge.Judge(line.LineType, line.Direction, planned, recorded, completedMonths).Band;
        string paid = string.Join(
            " and ",
            lastTwo.Select(i => $"{FixedAndEventJudge.FormatRand(recorded[i]!.Value)} in {MonthName(i)} (planned {FixedAndEventJudge.FormatRand(planned[i])})"));
        string reason = $"{line.Name} was paid {paid}, two recorded months running, so the amount looks changed.";

        return new Finding(line.Id, line.Name, line.Direction, SuggestionTrigger.FixedAmountChanged, band, reason);
    }

    // A completed month with something planned and nothing recorded on the line from then on. A late payment in a
    // later month means it was only late.
    private static Finding? EventFinding(Line line, decimal[] planned, decimal?[] recorded, int completedMonths)
    {
        int lastRecorded = Enumerable.Range(0, completedMonths).LastOrDefault(i => recorded[i] is not null, -1);
        List<int> missed =
        [
            .. Enumerable.Range(lastRecorded + 1, completedMonths - lastRecorded - 1).Where(i => planned[i] > 0)
        ];
        if (missed.Count == 0)
        {
            return null;
        }

        VarianceBand band = FixedAndEventJudge.Judge(line.LineType, line.Direction, planned, recorded, completedMonths).Band;
        string months = string.Join(
            " and ",
            missed.Select(i => $"{MonthName(i)} ({FixedAndEventJudge.FormatRand(planned[i])} planned)"));
        string reason = $"{line.Name} has nothing recorded for {months}.";

        return new Finding(line.Id, line.Name, line.Direction, SuggestionTrigger.EventMissed, band, reason);
    }

    private static string MonthName(int index) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(index + 1);
}
