using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// A month of a line that counts.
/// </summary>
/// <param name="Month">The first of the month.</param>
/// <param name="Planned">What was planned.</param>
/// <param name="Amount">What was recorded.</param>
/// <param name="ByMember">The same for each member who recorded something in the year.</param>
internal sealed record LineMonth(DateOnly Month, decimal Planned, decimal Amount, IReadOnlyDictionary<UserId, decimal> ByMember);

/// <summary>
/// A line followed through the years, up to the end of one of them.
/// </summary>
/// <param name="Line">The line, as that year's budget has it.</param>
/// <param name="FirstId">Its first ID, from the year it was added in.</param>
/// <param name="Months">The months that count, in order.</param>
internal sealed record LineHistory(HistoryLine Line, LineId FirstId, IReadOnlyList<LineMonth> Months)
{
    /// <summary>
    /// Follows a line back through the years. A month counts when it is covered and its category has no unsorted
    /// payments, from the first month in which something is planned or recorded on the line. When nothing is recorded on
    /// a fixed cost the month is left out, because it was most likely paid in another one.
    /// </summary>
    /// <param name="years">The household's years.</param>
    /// <param name="covered">The first of each covered month.</param>
    /// <param name="year">The year to follow it to.</param>
    /// <param name="line">The line in that year.</param>
    public static LineHistory Of(IReadOnlyList<HistoryYear> years, IReadOnlySet<DateOnly> covered, HistoryYear year, HistoryLine line)
    {
        List<(HistoryYear Year, HistoryLine Line)> chain = [(year, line)];
        while (chain[^1].Line.CopiedFrom is { } before
            && years.SelectMany(y => y.Lines.Select(l => (Year: y, Line: l))).FirstOrDefault(found => found.Line.Id == before) is { Line: not null } copied)
        {
            chain.Add(copied);
        }

        chain.Reverse();

        List<LineMonth> months = [];
        bool started = false;
        foreach ((HistoryYear from, HistoryLine then) in chain)
        {
            Actuals household = from.Recorded.Household;
            for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
            {
                decimal? recorded = household.ForLine(then.Id, month);
                decimal planned = then.Planned[month - 1];
                started |= recorded is not null || planned != 0m;

                DateOnly date = new(from.Year, month, 1);
                bool leftOut = recorded.GetValueOrDefault() == 0m && then is { Type: LineType.Fixed, Direction: LineDirection.Expense };
                if (started && !leftOut && household.UnsortedFor(then.CategoryId, month) is null && covered.Contains(date))
                {
                    months.Add(new LineMonth(
                        date,
                        planned,
                        recorded ?? 0m,
                        from.Recorded.Members.ToDictionary(member => member, member => from.Recorded.For(member).ForLine(then.Id, month) ?? 0m)));
                }
            }
        }

        return new LineHistory(line, chain[0].Line.Id, months);
    }

    /// <summary>The months of a year.</summary>
    /// <param name="year">The calendar year.</param>
    public IReadOnlyList<LineMonth> In(int year) => [.. Months.Where(month => month.Month.Year == year)];

    /// <summary>The months of a year that also count the year before, each with that one.</summary>
    /// <param name="year">The calendar year.</param>
    public IReadOnlyList<(LineMonth Now, LineMonth Before)> Comparable(int year) =>
    [
        .. In(year).Join(In(year - 1), now => now.Month.Month, before => before.Month.Month, (now, before) => (now, before))
    ];
}
