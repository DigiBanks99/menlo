using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements;

namespace Menlo.Lib.Insights;

/// <summary>
/// A category of a budget, by name.
/// </summary>
/// <param name="Id">The category.</param>
/// <param name="Name">Its name.</param>
public sealed record HistoryCategory(CategoryId Id, string Name)
{
    /// <summary>Gets its name with its parent's before it, which tells it from the others and is the same in every year.</summary>
    public string FullName { get; init; } = Name;

    /// <summary>Gets the category it is in, or <see langword="null"/> for a top-level one.</summary>
    public CategoryId? ParentId { get; init; }
}

/// <summary>
/// A payment for something that isn't on a line yet.
/// </summary>
/// <param name="Month">The month it was paid in, from 1 to 12.</param>
/// <param name="Day">The day of that month.</param>
/// <param name="CategoryId">The category it is on.</param>
/// <param name="Note">The payment's note, which names the merchant.</param>
/// <param name="Amount">What was paid, below zero for a refund.</param>
public sealed record UnsortedCost(int Month, int Day, CategoryId CategoryId, string Note, decimal Amount);

/// <summary>
/// A line that counts in the net of its year: net pay, other income or an expense.
/// </summary>
/// <param name="Id">The line.</param>
/// <param name="Name">Its name that year.</param>
/// <param name="CategoryId">The lowest-level category it is in.</param>
/// <param name="Direction">Whether it is income or an expense.</param>
/// <param name="Type">Its type.</param>
/// <param name="Planned">What it plans in each month, January first.</param>
public sealed record HistoryLine(
    LineId Id,
    string Name,
    CategoryId CategoryId,
    LineDirection Direction,
    LineType Type,
    IReadOnlyList<decimal> Planned)
{
    /// <summary>Gets the line of the year before that it was copied from, or <see langword="null"/> when it was new.</summary>
    public LineId? CopiedFrom { get; init; }

    /// <summary>Gets whether its plan has a seasonal variation.</summary>
    public bool IsSeasonal { get; init; }

    /// <summary>Gets whether it may be cut.</summary>
    public bool CanBeCut { get; init; }

    /// <summary>Gets each payer's share of the plan of an income line in each month, January first.</summary>
    public IReadOnlyDictionary<UserId, IReadOnlyList<decimal>> PlannedByMember { get; init; } = new Dictionary<UserId, IReadOnlyList<decimal>>();

    /// <summary>Gets what it plans in each month, January first, before seasonal variations, amounts set for one month and
    /// triggers that haven't happened.</summary>
    public IReadOnlyList<decimal> Baseline { get; init; } = Planned;

    /// <summary>Gets the amounts that were typed in for it, by the month they start in.</summary>
    public IReadOnlyList<TypedAmount> TypedAmounts { get; init; } = [];

    /// <summary>Gets the rises and falls that its plan knows of.</summary>
    public IReadOnlyList<KnownChange> KnownChanges { get; init; } = [];

    /// <summary>Gets the rises that its plan knows of.</summary>
    public IEnumerable<KnownChange> KnownRises => KnownChanges.Where(change => (change.Percent ?? change.Amount) > 0m);
}

/// <summary>
/// A change that a line's plan knows of: a yearly change, or what a trigger that has happened changed.
/// </summary>
/// <param name="Month">The month it starts in, from 1 to 12.</param>
/// <param name="Percent">The percentage it goes up by, below zero for a fall, or <see langword="null"/> when it is an amount.</param>
/// <param name="Amount">The amount it goes up by, below zero for a fall, or <see langword="null"/> when it is a percentage.</param>
/// <param name="Trigger">The trigger's name, or <see langword="null"/> for a yearly change.</param>
public sealed record KnownChange(int Month, decimal? Percent, decimal? Amount, string? Trigger = null);

/// <summary>
/// An amount that was typed in for a line, from a month on.
/// </summary>
/// <param name="Month">The month it starts in, from 1 to 12.</param>
/// <param name="Amount">The amount a month.</param>
public sealed record TypedAmount(int Month, decimal Amount);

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
    MemberActuals Recorded)
{
    /// <summary>Gets what was paid without a line, for the payments that have a note.</summary>
    public IReadOnlyList<UnsortedCost> UnsortedCosts { get; init; } = [];
}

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
    /// Gets the names of the members.
    /// </summary>
    public IReadOnlyDictionary<UserId, string> Members { get; init; } = new Dictionary<UserId, string>();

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
    /// Gets the last day of the last covered month of a year.
    /// </summary>
    /// <param name="year">A calendar year with a covered month.</param>
    public DateOnly LastCoveredDay(int year) => new DateOnly(year, CoveredMonths(year)[^1], 1).AddMonths(1).AddDays(-1);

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

    /// <summary>
    /// Follows a line back to the year it was added in, through the lines it was copied from.
    /// </summary>
    /// <param name="line">The line of any year.</param>
    /// <returns>Its line of each year, the oldest first, or nothing for a line that no year has.</returns>
    public IReadOnlyList<(HistoryYear Year, HistoryLine Line)> Follow(LineId line)
    {
        List<(HistoryYear Year, HistoryLine Line)> chain = [];
        for (LineId? next = line; next is { } id;)
        {
            (HistoryYear Year, HistoryLine Line) found = Years
                .SelectMany(year => year.Lines.Select(other => (Year: year, Line: other)))
                .FirstOrDefault(other => other.Line.Id == id);
            next = found.Line?.CopiedFrom;
            if (found.Line is not null)
            {
                chain.Insert(0, found);
            }
        }

        return chain;
    }

    /// <summary>
    /// Follows a line through every year it has, before and after the one it is given in.
    /// </summary>
    /// <param name="line">The line of any year.</param>
    /// <returns>Its line of each year, the oldest first, or nothing for a line that no year has.</returns>
    public IReadOnlyList<(HistoryYear Year, HistoryLine Line)> FollowEverywhere(LineId line)
    {
        LineId last = line;
        while (Years.SelectMany(year => year.Lines).FirstOrDefault(copy => copy.CopiedFrom == last) is { } copy)
        {
            last = copy.Id;
        }

        return Follow(last);
    }

    private static IEnumerable<int> MonthsOfYear => Enumerable.Range(1, PlanCalculator.MonthsInYear);

    // The coverage lists the accounts in the same order for every month
    private static readonly IEqualityComparer<IReadOnlyList<UncoveredAccount>> SameAccounts =
        EqualityComparer<IReadOnlyList<UncoveredAccount>>.Create(
            (one, other) => one is not null && other is not null && one.SequenceEqual(other),
            accounts => accounts.Aggregate(0, HashCode.Combine));
}
