using Menlo.Lib.Budget.Entities;
using System.Collections.Concurrent;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// Hands out budget years for tests on the database <see cref="PostgresApiFixture"/> shares with the whole test
/// session. It holds one budget per year, so every test that creates a budget, or needs a year with none, takes its
/// year from here and no two tests get the same one.
/// </summary>
public static class TestYears
{
    /// <summary>The first year handed out: after every year a test names directly, such as 2027.</summary>
    public const int First = 3000;

    /// <summary>
    /// The last year handed out: a home loan set up in it with the most months left still ends in a year that exists.
    /// </summary>
    public const int Last = BudgetAggregate.MaxYear - 1 - (HomeLoan.MaxMonthsLeft / 12);

    /// <summary>
    /// The last year a budget accepts, which is never handed out: tests of what can't go past it use it, and may
    /// find it already holds a budget.
    /// </summary>
    public const int LastBudgetYear = BudgetAggregate.MaxYear;

    private const int Count = Last - First + 1;

    // Each run starts somewhere else, so runs against a reused database rarely reach each other's years
    private static int _offset = Random.Shared.Next(Count);

    private static readonly ConcurrentDictionary<int, byte> Taken = new();

    /// <summary>
    /// A real calendar year, between <see cref="First"/> and <see cref="Last"/>, that no other test in this session
    /// has had and that held no budget when the session started.
    /// </summary>
    public static int Next()
    {
        for (int attempt = 0; attempt < Count; attempt++)
        {
            int year = First + (int)((uint)Interlocked.Increment(ref _offset) % Count);
            if (Taken.TryAdd(year, 0))
            {
                return year;
            }
        }

        throw new InvalidOperationException($"Every year from {First} to {Last} is taken. Reset the test database.");
    }

    /// <summary>
    /// Two years in a row, for a test that copies a budget to next year: the year returned and the one after it, which
    /// no other test in this session has had and which held no budget when the session started.
    /// </summary>
    public static int NextWithTheYearAfter()
    {
        for (int attempt = 0; attempt < Count; attempt++)
        {
            int year = Next();
            if (year < Last && Taken.TryAdd(year + 1, 0))
            {
                return year;
            }
        }

        throw new InvalidOperationException($"No two years in a row from {First} to {Last} are free. Reset the test database.");
    }

    /// <summary>
    /// The middle of three years in a row, for a test of something that also looks at the payments of the year before:
    /// no other test in this session has had any of them, and they held no budget when the session started.
    /// </summary>
    public static int NextWithTheYearsAround()
    {
        for (int attempt = 0; attempt < Count; attempt++)
        {
            int before = NextWithTheYearAfter();
            if (before + 1 < Last && Taken.TryAdd(before + 2, 0))
            {
                return before + 1;
            }
        }

        throw new InvalidOperationException($"No three years in a row from {First} to {Last} are free. Reset the test database.");
    }

    /// <summary>Keeps years that already hold a budget, from an earlier run on the same database, from being handed out.</summary>
    internal static void Reserve(IEnumerable<int> years)
    {
        foreach (int year in years)
        {
            Taken.TryAdd(year, 0);
        }
    }
}
