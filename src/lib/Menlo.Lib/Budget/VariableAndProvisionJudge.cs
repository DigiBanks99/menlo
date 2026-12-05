using System.Globalization;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Lib.Budget;

/// <summary>
/// Judges variable lines on their last three completed, recorded months of the year, and provisions on going over
/// their annual amount. Only recorded months count: a stand-in is skipped and a captured R0 is recorded.
/// </summary>
public static class VariableAndProvisionJudge
{
    /// <summary>How many completed, recorded months a variable line is judged on.</summary>
    public const int VariableWindow = 3;

    /// <summary>
    /// Judges a variable line: the last <see cref="VariableWindow"/> completed, recorded months of the year, summed
    /// against their allowances. It doesn't reach into last year, so early in the year the window has fewer months,
    /// and in January it has none.
    /// </summary>
    /// <param name="direction">Whether the line is income or an expense.</param>
    /// <param name="planned">What the line plans for each of the twelve months, January first.</param>
    /// <param name="recorded">What is recorded on the line for each of the twelve months, January first, or
    /// <see langword="null"/> for a month with nothing recorded.</param>
    /// <param name="completedMonths">How many months, from January, are completed.</param>
    /// <param name="isUnsorted">Whether an unsorted split covers the line, so it isn't judged until it is sorted.</param>
    public static LineJudgement JudgeVariable(
        LineDirection direction,
        IReadOnlyList<decimal> planned,
        IReadOnlyList<decimal?> recorded,
        int completedMonths,
        bool isUnsorted = false)
    {
        if (isUnsorted)
        {
            return LineJudgement.NotKnown;
        }

        List<int> window =
        [
            .. Enumerable.Range(0, Math.Min(completedMonths, PlanCalculator.MonthsInYear))
                .Where(i => recorded[i] is not null)
                .TakeLast(VariableWindow)
        ];
        if (window.Count == 0)
        {
            return LineJudgement.NotKnown;
        }

        decimal allowed = window.Sum(i => planned[i]);
        decimal actual = window.Sum(i => recorded[i]!.Value);
        VarianceBand band = VarianceBands.Judge(direction, allowed, actual);
        if (band == VarianceBand.OnPlan)
        {
            return new LineJudgement(band, null);
        }

        decimal difference = actual - allowed;
        string how = difference > 0 ? "over" : "under";
        return new LineJudgement(band, $"{FixedAndEventJudge.FormatRand(Math.Abs(difference))} {how}, last {VariableWindow} months");
    }

    /// <summary>
    /// Judges a provision. It has no judgement on pace: it is green while it is under its annual amount, then the
    /// bands judge what it is over by. Pace is information, so the text always says how much is used and left, or
    /// how much it is over. What is unused at the end of the year is better.
    /// </summary>
    /// <param name="direction">Whether the line is income or an expense.</param>
    /// <param name="planned">What the line plans for each of the twelve months, January first. They add up to the
    /// annual amount.</param>
    /// <param name="recorded">What is recorded on the line for each of the twelve months, January first, or
    /// <see langword="null"/> for a month with nothing recorded.</param>
    /// <param name="completedMonths">How many months, from January, are completed: 12 once the year is over.</param>
    /// <param name="isUnsorted">Whether an unsorted split covers the line, so it isn't judged until it is sorted.</param>
    public static LineJudgement JudgeProvision(
        LineDirection direction,
        IReadOnlyList<decimal> planned,
        IReadOnlyList<decimal?> recorded,
        int completedMonths,
        bool isUnsorted = false)
    {
        if (isUnsorted || recorded.All(r => r is null))
        {
            return LineJudgement.NotKnown;
        }

        decimal annual = planned.Sum();
        decimal used = recorded.Sum(r => r ?? 0m);
        if (used > annual)
        {
            VarianceBand overBand = VarianceBands.Judge(direction, annual, used);
            return new LineJudgement(overBand, $"{FixedAndEventJudge.FormatRand(used - annual)} over for the year");
        }

        string text = annual > 0
            ? $"{(used / annual).ToString("P0", CultureInfo.InvariantCulture).Replace(" %", "%")} used, {FixedAndEventJudge.FormatRand(annual - used)} left"
            : $"{FixedAndEventJudge.FormatRand(annual - used)} left";
        bool yearOver = completedMonths >= PlanCalculator.MonthsInYear;
        VarianceBand band = yearOver && VarianceBands.Judge(direction, annual, used) == VarianceBand.Better
            ? VarianceBand.Better
            : VarianceBand.OnPlan;
        return new LineJudgement(band, text);
    }
}
