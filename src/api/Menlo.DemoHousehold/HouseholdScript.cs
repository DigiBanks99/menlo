using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Statements.Enums;

namespace Menlo.DemoHousehold;

/// <summary>
/// One of the household's two members.
/// </summary>
internal enum Who
{
    A,
    B
}

/// <summary>
/// An account the household imports statements of.
/// </summary>
internal sealed record Account(Who Owner, StatementLayout Layout)
{
    public static readonly Account ChequeA = new(Who.A, StatementLayout.ChequeAccount);
    public static readonly Account ChequeB = new(Who.B, StatementLayout.ChequeAccount);
    public static readonly Account CardA = new(Who.A, StatementLayout.CreditCard);

    public static IReadOnlyList<Account> All { get; } = [ChequeA, ChequeB, CardA];
}

/// <summary>
/// What a line plans and what is recorded on it in one year.
/// </summary>
/// <param name="Planned">The planned amount of each month.</param>
/// <param name="Recorded">The amount recorded in each month. Nothing is recorded for a 0.</param>
/// <param name="PaidFrom">The account it is paid from, when that isn't the line's usual one.</param>
internal sealed record YearScript(decimal[] Planned, decimal[] Recorded, Account? PaidFrom = null);

/// <summary>
/// More on a line in some months of every year, which its plan has as a seasonal variation.
/// </summary>
internal sealed record SeasonScript(int[] Months, decimal More);

/// <summary>
/// A line over the years.
/// </summary>
/// <param name="Category">Its category.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type.</param>
/// <param name="PaidFrom">The account it is paid from or into. The account's owner is the line's payer.</param>
/// <param name="Merchant">What the statement calls it.</param>
/// <param name="Day">The day of the month it is paid.</param>
/// <param name="Years">Each year, the oldest first. A line that is new this year has only one.</param>
internal sealed record LineScript(
    string Category,
    string Name,
    LineType Type,
    Account PaidFrom,
    string Merchant,
    int Day,
    params YearScript[] Years)
{
    /// <summary>Whether it is income.</summary>
    public bool IsIncome { get; init; }

    /// <summary>Whether it can be cut.</summary>
    public bool CanBeCut { get; init; }

    /// <summary>The seasonal variation of its plan, or null.</summary>
    public SeasonScript? Season { get; init; }

    /// <summary>In how many equal payments a month's amount is paid, a week apart.</summary>
    public int Payments { get; init; } = 1;

    /// <summary>The year, or null when the line didn't exist yet.</summary>
    public YearScript? In(int yearsAgo) => yearsAgo < Years.Length ? Years[^(yearsAgo + 1)] : null;
}

/// <summary>
/// Payments of the current year to a merchant that has no line. They are unsorted, on a category without lines.
/// </summary>
internal sealed record UnsortedScript(string Category, string Merchant, Account PaidFrom, int Day, decimal[] Recorded);

/// <summary>
/// A month without a statement of one account.
/// </summary>
internal sealed record MissingStatement(int YearsAgo, int Month, Account Account);

/// <summary>
/// A made-up household: everything in it, and what must be found in it.
/// </summary>
/// <param name="Lines">Its lines.</param>
/// <param name="Unsorted">What it pays without a line.</param>
/// <param name="Missing">The statement that was never imported.</param>
/// <param name="Inflation">The inflation of each year in percent, the oldest first.</param>
/// <param name="Expected">The insights it must give.</param>
/// <param name="Quiet">What must stay quiet in it.</param>
internal sealed record HouseholdScript(
    IReadOnlyList<LineScript> Lines,
    UnsortedScript Unsorted,
    MissingStatement Missing,
    IReadOnlyList<decimal> Inflation,
    IReadOnlyList<ExpectedInsight> Expected,
    IReadOnlyList<QuietCase> Quiet)
{
    /// <summary>The complete years before the current one.</summary>
    public const int CompleteYears = 4;
}

/// <summary>
/// Short ways to write down the amounts of a year.
/// </summary>
internal static class Amounts
{
    /// <summary>The same amount every month.</summary>
    public static decimal[] Every(decimal amount) => [.. Enumerable.Repeat(amount, 12)];

    /// <summary>An amount in some months and nothing in the others.</summary>
    public static decimal[] Only(params (int Month, decimal Amount)[] months) => Every(0m).But(months);

    /// <summary>The same amounts, except in some months.</summary>
    public static decimal[] But(this decimal[] amounts, params (int Month, decimal Amount)[] months)
    {
        decimal[] changed = [.. amounts];
        foreach ((int month, decimal amount) in months)
        {
            changed[month - 1] = amount;
        }

        return changed;
    }

    /// <summary>The same amounts, and another one from a month to December.</summary>
    public static decimal[] From(this decimal[] amounts, int month, decimal amount) =>
        [.. amounts.Select((before, index) => index + 1 < month ? before : amount)];

    /// <summary>A year in which exactly what was planned is recorded.</summary>
    public static YearScript OnPlan(decimal[] amounts, Account? paidFrom = null) => new(amounts, amounts, paidFrom);

    /// <summary>A year in which the same amount is planned and recorded every month.</summary>
    public static YearScript OnPlan(decimal amount, Account? paidFrom = null) => OnPlan(Every(amount), paidFrom);

    /// <summary>A year with the same amount planned every month.</summary>
    public static YearScript Year(decimal planned, params decimal[] recorded) => new(Every(planned), recorded);
}
