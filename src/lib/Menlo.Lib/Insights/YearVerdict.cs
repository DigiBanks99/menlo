using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Lib.Insights;

/// <summary>
/// How a year went against its plan, over its covered months.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="IsOver">Whether the year is over.</param>
/// <param name="Months">The covered months it is based on, from 1 to 12, in order.</param>
/// <param name="Recorded">The recorded net: income less costs, unsorted payments included.</param>
/// <param name="Planned">The planned net of the same months.</param>
/// <param name="Band">How the recorded net compares with the planned one. A higher net is better.</param>
/// <param name="Effects">What made the difference, largest first. The amounts add up to <see cref="Difference"/>.</param>
/// <param name="Pace">How far from plan the year ends at the pace of its last covered months, below zero when it ends
/// behind, or <see langword="null"/> when that can't be said.</param>
public sealed record YearVerdict(
    int Year,
    bool IsOver,
    IReadOnlyList<int> Months,
    decimal Recorded,
    decimal Planned,
    VarianceBand Band,
    IReadOnlyList<NetEffect> Effects,
    decimal? Pace)
{
    /// <summary>How many of the last covered months set the pace.</summary>
    public const int PaceMonths = 3;

    /// <summary>Gets the recorded net less the planned one: negative when the household kept less than planned.</summary>
    public decimal Difference => Recorded - Planned;

    /// <summary>
    /// Gets the effects that explain the verdict, largest first: the ones in the direction of the difference, or all of
    /// them when the year is on plan.
    /// </summary>
    public IEnumerable<NetEffect> Reasons => Band == VarianceBand.OnPlan
        ? Effects
        : Effects.Where(effect => Math.Sign(effect.Amount) == Math.Sign(Difference));

    /// <summary>
    /// Works out a year's verdict.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="year">A year of it with a covered month.</param>
    public static YearVerdict Of(HouseholdHistory history, HistoryYear year)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(year);

        IReadOnlyList<int> months = history.CoveredMonths(year.Year);
        if (months.Count == 0)
        {
            throw new ArgumentException($"{year.Year} has no covered month.", nameof(year));
        }

        decimal planned = months.Sum(month => PlannedNet(year, month));
        decimal recorded = months.Sum(month => RecordedNet(year, month));
        bool isOver = year.Year < history.CurrentMonth.Year;

        return new YearVerdict(
            year.Year,
            isOver,
            months,
            recorded,
            planned,
            VarianceBands.Judge(LineDirection.Income, planned, recorded),
            EffectsOf(year, months),
            isOver ? null : PaceOf(year, months));
    }

    private static decimal PlannedNet(HistoryYear year, int month) =>
        year.Lines.Sum(line => InNet(line.Direction, line.Planned[month - 1]));

    private static decimal RecordedNet(HistoryYear year, int month) =>
        year.Lines.Sum(line => InNet(line.Direction, RecordedOn(year, line, month)))
        + year.Recorded.Household.UnsortedIncomeTotal(month)
        - year.Recorded.Household.UnsortedExpensesTotal(month);

    // Which line an unsorted payment is for isn't known, so its category answers for all of its lines
    private static IReadOnlyList<NetEffect> EffectsOf(HistoryYear year, IReadOnlyList<int> months)
    {
        ILookup<Budget.ValueObjects.CategoryId, HistoryLine> lines = year.Lines.ToLookup(line => line.CategoryId);
        Actuals recorded = year.Recorded.Household;

        return
        [
            .. year.Categories
                .SelectMany(category =>
                {
                    NetEffect[] held = [.. lines[category.Id].Select(line => new NetEffect(line.Name, EffectOf(line)))];
                    return months.Any(month => recorded.UnsortedFor(category.Id, month) is not null)
                        ? [new NetEffect(category.Name, held.Sum(line => line.Amount) + UnsortedOn(category))]
                        : held;
                })
                .Where(effect => Math.Round(effect.Amount, 2) != 0m)
                .OrderByDescending(effect => Math.Abs(effect.Amount))
                .ThenBy(effect => effect.Name, StringComparer.OrdinalIgnoreCase)
        ];

        decimal EffectOf(HistoryLine line) =>
            months.Sum(month => InNet(line.Direction, RecordedOn(year, line, month) - line.Planned[month - 1]));

        decimal UnsortedOn(HistoryCategory category) =>
            months.Sum(month => recorded.UnsortedIncomeFor(category.Id, month) - recorded.UnsortedExpensesFor(category.Id, month));
    }

    // The average of the last covered months stands for every month that isn't in the figures
    private static decimal? PaceOf(HistoryYear year, IReadOnlyList<int> months)
    {
        int left = PlanCalculator.MonthsInYear - months.Count;
        return months.Count < PaceMonths || left == 0
            ? null
            : months.Sum(Difference) + (months.TakeLast(PaceMonths).Average(Difference) * left);

        decimal Difference(int month) => RecordedNet(year, month) - PlannedNet(year, month);
    }

    private static decimal RecordedOn(HistoryYear year, HistoryLine line, int month) =>
        year.Recorded.Household.ForLine(line.Id, month) ?? 0m;

    private static decimal InNet(LineDirection direction, decimal amount) => direction == LineDirection.Income ? amount : -amount;
}
