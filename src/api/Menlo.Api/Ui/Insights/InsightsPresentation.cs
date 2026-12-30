using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Api.Ui.Statements;
using Menlo.Lib.Budget;
using Menlo.Lib.Insights;
using Menlo.Lib.Statements;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// How Insights puts a year in words.
/// </summary>
internal static class InsightsPresentation
{
    private const int ReasonsShown = 3;

    /// <summary>Months in words, a row of them by its first and last: "January to April and June to September".</summary>
    /// <param name="months">The months, from 1 to 12, in order.</param>
    public static string Months(IReadOnlyList<int> months)
    {
        List<(int First, int Last)> rows = [];
        foreach (int month in months)
        {
            if (rows.Count > 0 && rows[^1].Last == month - 1)
            {
                rows[^1] = (rows[^1].First, month);
            }
            else
            {
                rows.Add((month, month));
            }
        }

        return Joined([.. rows.Select(row => row.First == row.Last ? Name(row.First) : $"{Name(row.First)} to {Name(row.Last)}")]);

        static string Name(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);
    }

    /// <summary>
    /// Which statements some months wait for, in a sentence, and which only have to be finished in another.
    /// </summary>
    /// <param name="waiting">The months and what they wait for.</param>
    /// <param name="members">The members, who name the accounts.</param>
    public static IEnumerable<string> Waiting(WaitingMonths waiting, IReadOnlyList<MemberDto> members)
    {
        string months = $"{Months(waiting.Months)} {(waiting.Months.Count == 1 ? "waits" : "wait")}";

        List<string> missing = [.. waiting.Accounts.Where(account => !account.IsImported).Select(AccountOf)];
        if (missing.Count > 0)
        {
            yield return $"{months} for {(missing.Count == 1 ? "a statement" : "statements")}: {Joined(missing)}.";
        }

        List<string> unfinished = [.. waiting.Accounts.Where(account => account.IsImported).Select(AccountOf)];
        if (unfinished.Count > 0)
        {
            yield return $"{months} until {(unfinished.Count == 1 ? "this statement is" : "these statements are")} finished: {Joined(unfinished)}.";
        }

        string AccountOf(UncoveredAccount account) =>
            $"{StatementsPresentation.Member(members, account.MemberId.Value)}'s {StatementsPresentation.Layout(account.Layout).ToLowerInvariant()}";
    }

    /// <summary>The conclusion about a year.</summary>
    /// <param name="verdict">The year's verdict.</param>
    public static string Title(YearVerdict verdict) => verdict.Band == VarianceBand.OnPlan
        ? verdict.IsOver ? "You were on plan" : "You are on plan"
        : Kept(verdict.Difference);

    /// <summary>
    /// What explains the conclusion: the judgement, or how far off a year on plan is, then the largest reasons and where
    /// the year is heading.
    /// </summary>
    /// <param name="verdict">The year's verdict.</param>
    /// <param name="judgement">Its judgement.</param>
    public static string Reasons(YearVerdict verdict, PlanJudgement judgement)
    {
        bool onPlan = verdict.Band == VarianceBand.OnPlan;
        List<string> sentences = [$"{(onPlan ? Kept(verdict.Difference) : judgement.Text)}."];

        List<string> reasons = [.. verdict.Reasons.Take(ReasonsShown).Select(effect => $"{effect.Name} ({MoneyFormat.WholeRand(effect.Amount)})")];
        if (reasons.Count > 0)
        {
            string what = onPlan ? "difference" : "reason";
            string verb = verdict.IsOver ? "was" : "is";
            string verbs = verdict.IsOver ? "were" : "are";
            sentences.Add($"The largest {(reasons.Count == 1 ? $"{what} {verb}" : $"{what}s {verbs}")} {Joined(reasons)}.");
        }

        if (verdict.Pace is { } pace)
        {
            sentences.Add($"At the pace of the last three months, the year ends {Ending(pace)}.");
        }

        return string.Join(' ', sentences);
    }

    private static string Kept(decimal difference) => Math.Round(difference, MidpointRounding.AwayFromZero) switch
    {
        0m => "You kept what you planned",
        < 0m => $"You kept {MoneyFormat.WholeRand(-difference)} less than planned",
        _ => $"You kept {MoneyFormat.WholeRand(difference)} more than planned"
    };

    // An estimate, so no closer than R100
    private static string Ending(decimal pace) => (Math.Round(pace / 100m, MidpointRounding.AwayFromZero) * 100m) switch
    {
        0m => "on plan",
        < 0m and var behind => $"about {MoneyFormat.WholeRand(-behind)} behind plan",
        var ahead => $"about {MoneyFormat.WholeRand(ahead)} ahead of plan"
    };

    private static string Joined(IReadOnlyList<string> parts) =>
        parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}";
}
