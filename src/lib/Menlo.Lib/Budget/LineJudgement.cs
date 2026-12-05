using Menlo.Lib.Budget.Entities;
using System.Globalization;

namespace Menlo.Lib.Budget;

/// <summary>
/// How a line is doing against its plan: the band that colours it and the short text beside it.
/// </summary>
/// <param name="Band">The band the line is in.</param>
/// <param name="Text">What is off, or <see langword="null"/> when the line is on plan, nothing is known yet or there
/// is nothing to say. A judgement flags, it doesn't suggest.</param>
public readonly record struct LineJudgement(VarianceBand Band, string? Text)
{
    /// <summary>Gets a judgement of nothing known yet, with no text.</summary>
    public static LineJudgement NotKnown { get; } = new(VarianceBand.NotKnown, null);
}

/// <summary>
/// Judges fixed and event lines on their variance year to date. Only completed months that have something recorded
/// count: a stand-in is skipped, a captured R0 is recorded, and the current month isn't counted until it ends.
/// </summary>
public static class FixedAndEventJudge
{
    /// <summary>
    /// Judges a fixed or event line.
    /// </summary>
    /// <param name="lineType">The line's type: <see cref="LineType.Fixed"/> or <see cref="LineType.Event"/>.</param>
    /// <param name="direction">Whether the line is income or an expense.</param>
    /// <param name="planned">What the line plans for each of the twelve months, January first.</param>
    /// <param name="recorded">What is recorded on the line for each of the twelve months, January first, or
    /// <see langword="null"/> for a month with nothing recorded.</param>
    /// <param name="completedMonths">How many months, from January, are completed: 12 for a past year, 0 for a later
    /// year, and the month before the current one in the current year.</param>
    /// <param name="isUnsorted">Whether an unsorted split covers the line, so it isn't judged until it is sorted.</param>
    public static LineJudgement Judge(
        LineType lineType,
        LineDirection direction,
        IReadOnlyList<decimal> planned,
        IReadOnlyList<decimal?> recorded,
        int completedMonths,
        bool isUnsorted = false)
    {
        if (lineType is not (LineType.Fixed or LineType.Event))
        {
            throw new ArgumentOutOfRangeException(nameof(lineType), lineType, "Only fixed and event lines are judged here.");
        }

        if (isUnsorted)
        {
            return LineJudgement.NotKnown;
        }

        List<(decimal Planned, decimal Actual)> months =
        [
            .. Enumerable.Range(0, Math.Min(completedMonths, PlanCalculator.MonthsInYear))
                .Where(i => recorded[i] is not null)
                .Select(i => (planned[i], recorded[i]!.Value))
        ];
        if (months.Count == 0)
        {
            return LineJudgement.NotKnown;
        }

        decimal plannedToDate = months.Sum(m => m.Planned);
        decimal actualToDate = months.Sum(m => m.Actual);
        VarianceBand band = VarianceBands.Judge(direction, plannedToDate, actualToDate);
        if (band == VarianceBand.OnPlan)
        {
            return new LineJudgement(band, null);
        }

        if (lineType == LineType.Fixed && HasSameDifferenceTwice(direction, months))
        {
            return new LineJudgement(band, "Price may have changed");
        }

        decimal difference = actualToDate - plannedToDate;
        string how = difference > 0 ? "over" : "under";
        string span = lineType == LineType.Fixed ? "to date" : "for the year";
        return new LineJudgement(band, $"{FormatRand(Math.Abs(difference))} {how} {span}");
    }

    // Two or more completed months off plan by the same amount, within R50, the same way
    private static bool HasSameDifferenceTwice(LineDirection direction, List<(decimal Planned, decimal Actual)> months)
    {
        List<decimal> off =
        [
            .. months
                .Where(m => VarianceBands.Judge(direction, m.Planned, m.Actual) != VarianceBand.OnPlan)
                .Select(m => m.Actual - m.Planned)
        ];
        return off.Any(anchor => off.Count(d => Math.Abs(d - anchor) <= VarianceBands.OnPlanAmount) >= 2);
    }

    internal static string FormatRand(decimal amount)
    {
        decimal rounded = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        string format = rounded == Math.Truncate(rounded) ? "N0" : "N2";
        string number = rounded.ToString(format, CultureInfo.InvariantCulture).Replace(',', ' ');
        return $"R{number}";
    }
}
