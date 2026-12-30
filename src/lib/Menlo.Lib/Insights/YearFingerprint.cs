using Menlo.Lib.Budget;
using Menlo.Lib.Common.ValueObjects;
using System.Security.Cryptography;
using System.Text.Json;

namespace Menlo.Lib.Insights;

/// <summary>
/// Says whether anything that a year's insights are worked out from has changed.
/// </summary>
public static class YearFingerprint
{
    // What is hashed is anonymous types, which only have properties without a setter
    private static readonly JsonSerializerOptions Everything = new(InsightsJson.Options) { IgnoreReadOnlyProperties = false };

    /// <summary>
    /// Makes the fingerprint of a year: a hash of everything its verdict and its stories read. That includes the years
    /// before it, which it is compared with, and nothing that doesn't count, such as a payment in a month that isn't
    /// covered.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="inflation">The inflation that counts for the year, or <see langword="null"/> when none is known.</param>
    /// <param name="year">The calendar year.</param>
    /// <param name="author">Who writes the stories, or <see langword="null"/> when they are told in simple sentences.</param>
    /// <param name="rules">The version of the rules.</param>
    public static string Of(HouseholdHistory history, Inflation? inflation, int year, StoryAuthor? author = null, int rules = InsightRules.Version)
    {
        ArgumentNullException.ThrowIfNull(history);

        // What the database gives in no set order is sorted, so that the order changes nothing
        var read = new
        {
            Rules = rules,
            Author = author,
            IsOver = year < history.CurrentMonth.Year,
            Inflation = inflation,
            Members = history.Members.OrderBy(member => member.Key.Value).Select(member => new { member.Key, member.Value }),
            Years = history.Years.Where(budget => budget.Year <= year).OrderBy(budget => budget.Year).Select(budget => YearOf(budget, history.CoveredMonths(budget.Year)))
        };

        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(read, Everything)));
    }

    private static object YearOf(HistoryYear year, IReadOnlyList<int> covered)
    {
        List<HistoryLine> lines = [.. year.Lines.OrderBy(line => line.Id.Value)];
        List<HistoryCategory> categories = [.. year.Categories.OrderBy(category => category.Id.Value)];

        return new
        {
            year.Year,
            Covered = covered,
            Categories = categories,
            Lines = lines.Select(line => new
            {
                Line = line with
                {
                    PlannedByMember = new Dictionary<UserId, IReadOnlyList<decimal>>(),
                    TypedAmounts = [.. line.TypedAmounts.OrderBy(typed => typed.Month)],
                    KnownChanges = [.. line.KnownChanges.OrderBy(change => change.Month).ThenBy(change => change.Trigger, StringComparer.Ordinal).ThenBy(change => change.Percent).ThenBy(change => change.Amount)]
                },
                PlannedByMember = line.PlannedByMember.OrderBy(member => member.Key.Value).Select(member => new { member.Key, member.Value })
            }),
            Recorded = year.Recorded.Members
                .OrderBy(member => member.Value)
                .Select(member => new { Member = member, Months = covered.Select(month => MonthOf(year.Recorded.For(member), month)) }),
            Unsorted = year.UnsortedCosts
                .Where(cost => covered.Contains(cost.Month))
                .OrderBy(cost => cost.Month)
                .ThenBy(cost => cost.Day)
                .ThenBy(cost => cost.CategoryId.Value)
                .ThenBy(cost => cost.Note, StringComparer.Ordinal)
                .ThenBy(cost => cost.Amount)
        };

        object MonthOf(Actuals recorded, int month) => new
        {
            Lines = lines.Select(line => recorded.ForLine(line.Id, month)),
            Unsorted = categories.Select(category => recorded.UnsortedFor(category.Id, month)),
            UnsortedIncome = categories.Select(category => recorded.UnsortedIncomeFor(category.Id, month))
        };
    }
}
