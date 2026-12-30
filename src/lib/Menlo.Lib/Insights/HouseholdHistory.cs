using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Statements;

namespace Menlo.Lib.Insights;

/// <summary>
/// A category of a budget, by name.
/// </summary>
/// <param name="Id">The category.</param>
/// <param name="Name">Its name.</param>
public sealed record HistoryCategory(CategoryId Id, string Name);

/// <summary>
/// A line that counts in the net of its year: net pay, other income or an expense.
/// </summary>
/// <param name="Id">The line.</param>
/// <param name="Name">Its name that year.</param>
/// <param name="CategoryId">The lowest-level category it is in.</param>
/// <param name="Direction">Whether it is income or an expense.</param>
/// <param name="Planned">What it plans in each month, January first.</param>
public sealed record HistoryLine(LineId Id, string Name, CategoryId CategoryId, LineDirection Direction, IReadOnlyList<decimal> Planned);

/// <summary>
/// A budget year: its lines and what was recorded.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Categories">The budget's categories.</param>
/// <param name="Lines">The lines that count in its net.</param>
/// <param name="Recorded">What the year's payments add up to, by month and member. The plan never stands in.</param>
public sealed record HistoryYear(
    int Year,
    IReadOnlyList<HistoryCategory> Categories,
    IReadOnlyList<HistoryLine> Lines,
    MemberActuals Recorded);

/// <summary>
/// Months of a year that have payments but aren't covered, because the same accounts keep them waiting.
/// </summary>
/// <param name="Months">The months, from 1 to 12, in order.</param>
/// <param name="Accounts">The accounts whose statements are missing or not finished.</param>
public sealed record WaitingMonths(IReadOnlyList<int> Months, IReadOnlyList<UncoveredAccount> Accounts);

/// <summary>
/// Everything Insights is worked out from: every budget year with what was recorded in it, and the months the
/// household's statements cover.
/// </summary>
/// <param name="CurrentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
/// <param name="Years">The years, the oldest first.</param>
/// <param name="Coverage">The months the statements cover.</param>
public sealed record HouseholdHistory(DateOnly CurrentMonth, IReadOnlyList<HistoryYear> Years, StatementCoverage Coverage)
{
    /// <summary>
    /// Gets the years with a covered month, the oldest first.
    /// </summary>
    public IReadOnlyList<HistoryYear> CoveredYears => [.. Years.Where(year => CoveredMonths(year.Year).Count > 0)];

    /// <summary>
    /// Gets the covered months of a year, from 1 to 12, in order.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    public IReadOnlyList<int> CoveredMonths(int year) => [.. MonthsOfYear.Where(month => Coverage.Covers(new DateOnly(year, month, 1)))];

    /// <summary>
    /// Gets the months of a year that have payments but aren't covered, together where the same accounts keep them
    /// waiting.
    /// </summary>
    /// <param name="year">The year.</param>
    public IReadOnlyList<WaitingMonths> Waiting(HistoryYear year)
    {
        ArgumentNullException.ThrowIfNull(year);

        return
        [
            .. MonthsOfYear
                .Where(year.Recorded.Household.HasPayments)
                .Select(month => (Month: month, Accounts: Coverage.Missing(new DateOnly(year.Year, month, 1))))
                .Where(waiting => waiting.Accounts.Count > 0)
                .GroupBy(waiting => waiting.Accounts, waiting => waiting.Month, SameAccounts)
                .Select(group => new WaitingMonths([.. group], group.Key))
        ];
    }

    private static IEnumerable<int> MonthsOfYear => Enumerable.Range(1, PlanCalculator.MonthsInYear);

    // The coverage lists the accounts in the same order for every month
    private static readonly IEqualityComparer<IReadOnlyList<UncoveredAccount>> SameAccounts =
        EqualityComparer<IReadOnlyList<UncoveredAccount>>.Create(
            (one, other) => one is not null && other is not null && one.SequenceEqual(other),
            accounts => accounts.Aggregate(0, HashCode.Combine));
}
