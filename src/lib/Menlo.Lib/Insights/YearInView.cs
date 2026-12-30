using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// The year that insights are found for, with the years before it.
/// </summary>
internal sealed class YearInView
{
    private readonly HashSet<DateOnly> _covered;

    public YearInView(HouseholdHistory history, HistoryYear year, Inflation? inflation)
    {
        History = history;
        Budget = year;
        Inflation = inflation?.Percent;
        Years = [.. history.Years.Where(budget => budget.Year <= year.Year).OrderBy(budget => budget.Year)];
        Covered = [.. Years.SelectMany(budget => history.CoveredMonths(budget.Year).Select(month => new DateOnly(budget.Year, month, 1)))];
        _covered = [.. Covered];

        int last = IsComplete(Year) ? Year : Year - 1;
        LastCompleteYear = IsComplete(last) && IsComplete(last - 1) ? last : null;
    }

    public HouseholdHistory History { get; }

    /// <summary>The year's budget.</summary>
    public HistoryYear Budget { get; }

    public int Year => Budget.Year;

    /// <summary>The inflation that counts for it in percent, or null when none is known.</summary>
    public decimal? Inflation { get; }

    /// <summary>Its budget and those before it, the oldest first.</summary>
    public IReadOnlyList<HistoryYear> Years { get; }

    /// <summary>The first of each covered month up to the end of it, in order.</summary>
    public IReadOnlyList<DateOnly> Covered { get; }

    /// <summary>The last year with every month covered, when the one before it has too. It is this year or the last one.</summary>
    public int? LastCompleteYear { get; }

    /// <summary>
    /// Follows a line back through the years. A month counts when it is covered and its category has no unsorted
    /// payments.
    /// </summary>
    public LineHistory Follow(HistoryLine line)
    {
        IReadOnlyList<(HistoryYear Year, HistoryLine Line)> chain = ChainOf(line);
        return new LineHistory(line, chain[0].Line.Id,
        [
            .. chain.SelectMany(then => CoveredIn(then.Year)
                .Where(month => then.Year.Recorded.Household.UnsortedFor(then.Line.CategoryId, month.Month) is null)
                .Select(month => new CostMonth(
                    month,
                    then.Line.Planned[month.Month - 1],
                    then.Year.Recorded.Household.ForLine(then.Line.Id, month.Month) ?? 0m,
                    ByMember(then.Year, recorded => recorded.ForLine(then.Line.Id, month.Month) ?? 0m))))
        ]);
    }

    /// <summary>
    /// Adds up what a category cost: the lines it has this year, each followed back, and what was unsorted on the
    /// category with its full name.
    /// </summary>
    public CostHistory Follow(HistoryCategory category)
    {
        List<HistoryLine> lines = [.. CostLines.Where(line => line.CategoryId == category.Id)];
        ILookup<int, HistoryLine> byYear = lines.SelectMany(ChainOf).ToLookup(then => then.Year.Year, then => then.Line);

        return new CostHistory(
            category,
            FromTheStart(Years.SelectMany(year =>
            {
                List<CategoryId> named = [.. year.Categories.Where(other => other.FullName == category.FullName).Select(other => other.Id)];
                return Months(
                    year,
                    byYear[year.Year],
                    (recorded, month) => named.Sum(id => recorded.UnsortedExpensesFor(id, month)));
            })),
            lines.Any(line => line.IsSeasonal));
    }

    /// <summary>Adds up every cost, unsorted ones too.</summary>
    public CostHistory FollowAllCosts() => new(
        new AllCosts(),
        FromTheStart(Years.SelectMany(year => Months(
            year,
            year.Lines.Where(line => line.Direction == LineDirection.Expense),
            (recorded, month) => recorded.UnsortedExpensesTotal(month)))),
        CostLines.Any(line => line.IsSeasonal));

    /// <summary>The lines of this year's budget that are costs.</summary>
    public IEnumerable<HistoryLine> CostLines => Budget.Lines.Where(line => line.Direction == LineDirection.Expense);

    /// <summary>What was received in a month, unsorted income too.</summary>
    /// <param name="year">The year.</param>
    /// <param name="recorded">What was recorded in it, by everyone or by one member.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static decimal IncomeIn(HistoryYear year, Actuals recorded, int month) =>
        year.Lines.Where(line => line.Direction == LineDirection.Income).Sum(line => recorded.ForLine(line.Id, month) ?? 0m)
        + recorded.UnsortedIncomeTotal(month);

    // From the first month in which something is planned or recorded, so that what came before isn't taken for R0
    public static IReadOnlyList<CostMonth> FromTheStart(IEnumerable<CostMonth> months) =>
        [.. months.SkipWhile(month => month.Planned == 0m && month.Amount == 0m)];

    private IReadOnlyList<(HistoryYear Year, HistoryLine Line)> ChainOf(HistoryLine line)
    {
        List<(HistoryYear Year, HistoryLine Line)> chain = [(Budget, line)];
        while (chain[^1].Line.CopiedFrom is { } before
            && Years.SelectMany(year => year.Lines.Select(l => (Year: year, Line: l))).FirstOrDefault(found => found.Line.Id == before) is { Line: not null } copied)
        {
            chain.Add(copied);
        }

        chain.Reverse();
        return chain;
    }

    private IEnumerable<CostMonth> Months(HistoryYear year, IEnumerable<HistoryLine> lines, Func<Actuals, int, decimal> unsorted)
    {
        List<HistoryLine> all = [.. lines];
        return CoveredIn(year).Select(month => new CostMonth(
            month,
            all.Sum(line => line.Planned[month.Month - 1]),
            CostIn(year.Recorded.Household, month.Month),
            ByMember(year, recorded => CostIn(recorded, month.Month))));

        decimal CostIn(Actuals recorded, int month) => all.Sum(line => recorded.ForLine(line.Id, month) ?? 0m) + unsorted(recorded, month);
    }

    private IEnumerable<DateOnly> CoveredIn(HistoryYear year) => Covered.Where(month => month.Year == year.Year);

    private bool IsComplete(int year) => Enumerable.Range(1, PlanCalculator.MonthsInYear).All(month => _covered.Contains(new DateOnly(year, month, 1)));

    private static Dictionary<UserId, decimal> ByMember(HistoryYear year, Func<Actuals, decimal> amount) =>
        year.Recorded.Members.ToDictionary(member => member, member => amount(year.Recorded.For(member)));
}
