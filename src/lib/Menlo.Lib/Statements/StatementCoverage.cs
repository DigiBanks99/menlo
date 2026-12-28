using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Enums;

namespace Menlo.Lib.Statements;

/// <summary>
/// The days one statement covers, of one member's account.
/// </summary>
/// <param name="MemberId">The member whose account it is.</param>
/// <param name="Layout">The kind of account.</param>
/// <param name="FirstDay">The first day it covers, or <see langword="null"/> until that is known.</param>
/// <param name="LastDay">The last day it covers, or <see langword="null"/> until that is known.</param>
/// <param name="IsFinished">Whether every row on it is decided.</param>
public sealed record StatementDays(UserId MemberId, StatementLayout Layout, DateOnly? FirstDay, DateOnly? LastDay, bool IsFinished);

/// <summary>
/// An account that keeps a month from being covered.
/// </summary>
/// <param name="MemberId">The member whose account it is.</param>
/// <param name="Layout">The kind of account.</param>
/// <param name="IsImported">Whether its statements for the month are all in, and only have to be finished.</param>
public sealed record UncoveredAccount(UserId MemberId, StatementLayout Layout, bool IsImported);

/// <summary>
/// Works out which months the household's statements cover. A month is covered when the finished statements of every
/// account the household has imported include every day of it. A statement counts only once it is finished, because an
/// undecided row may be the payment that seems to be missing. An account that was never imported isn't waited for.
/// </summary>
/// <param name="statements">Every statement the household has imported.</param>
public sealed class StatementCoverage(IReadOnlyCollection<StatementDays> statements)
{
    /// <summary>
    /// Gets whether a month is covered. No month is while nothing is imported.
    /// </summary>
    /// <param name="month">Any day of the month.</param>
    public bool Covers(DateOnly month) => statements.Count > 0 && Missing(month).Count == 0;

    /// <summary>
    /// Gets the accounts that keep a month from being covered.
    /// </summary>
    /// <param name="month">Any day of the month.</param>
    public IReadOnlyList<UncoveredAccount> Missing(DateOnly month) =>
    [
        .. statements
            .GroupBy(statement => (statement.MemberId, statement.Layout))
            .Where(account => !IncludeEveryDay(account.Where(statement => statement.IsFinished), month))
            .Select(account => new UncoveredAccount(account.Key.MemberId, account.Key.Layout, IncludeEveryDay(account, month)))
    ];

    // Walks from the first day of the month over statements that meet or overlap, up to its last day
    private static bool IncludeEveryDay(IEnumerable<StatementDays> statements, DateOnly month)
    {
        DateOnly next = new(month.Year, month.Month, 1);
        DateOnly last = new(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
        foreach (StatementDays statement in statements.OrderBy(statement => statement.FirstDay))
        {
            if (statement is { FirstDay: { } from, LastDay: { } to } && from <= next && to >= next)
            {
                if (to >= last)
                {
                    return true;
                }

                next = to.AddDays(1);
            }
        }

        return false;
    }
}
