using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Statements;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using System.Globalization;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// How statements read on a page: their account, days and rows in words.
/// </summary>
public static class StatementsPresentation
{
    /// <summary>What the page says while the agent works on the rows with no line.</summary>
    public const string LookingForLines = "Looking for likely lines. You can carry on meanwhile.";

    /// <summary>What the page says when the agent ran out of time.</summary>
    public const string NoSuggestions = "Menlo ran out of time looking for likely lines, so the rest is up to you.";

    private const string FullDate = "d MMM yyyy";

    /// <summary>A member's name.</summary>
    public static string Member(IReadOnlyList<MemberDto> members, Guid id) =>
        members.FirstOrDefault(member => member.Id == id)?.DisplayName ?? "Unknown member";

    /// <summary>The kind of account.</summary>
    public static string Layout(StatementLayout layout) => layout switch
    {
        StatementLayout.ChequeAccount => "Cheque account",
        _ => "Credit card"
    };

    /// <summary>The days covered: "16 Nov 2026 to 15 Dec 2026", or that they aren't known.</summary>
    public static string Period(DateOnly? firstDay, DateOnly? lastDay) =>
        firstDay is { } first && lastDay is { } last ? $"{Date(first)} to {Date(last)}" : "Days covered not known";

    /// <summary>When a statement was uploaded, in South African time: "16 Dec, 09:30".</summary>
    public static string Uploaded(DateTimeOffset uploadedAt) =>
        TimeZoneInfo.ConvertTime(uploadedAt, BudgetCalendar.Zone).ToString("d MMM, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>How many rows a statement has.</summary>
    public static string Rows(int count) => count == 1 ? "1 row" : $"{count.ToString(CultureInfo.InvariantCulture)} rows";

    /// <summary>How many rows couldn't be read, or null when all were.</summary>
    public static string? UnreadRows(int count) => count switch
    {
        0 => null,
        1 => "Menlo couldn't read 1 row. It shows below as it was printed.",
        _ => $"Menlo couldn't read {count.ToString(CultureInfo.InvariantCulture)} rows. They show below as they were printed."
    };

    /// <summary>How many rows still have to be decided.</summary>
    public static string RowsToDecide(int count) => $"{Rows(count)} to decide";

    /// <summary>
    /// What confirming does: "Record 41 payments, including 6 suggested lines, match 3, leave out 2". Null when it would do
    /// nothing.
    /// </summary>
    public static string? Confirm(int payments, int matches, int leftOut, int suggested = 0)
    {
        List<string> parts = [];
        if (payments > 0)
        {
            parts.Add($"record {Number(payments)} {(payments == 1 ? "payment" : "payments")}");
        }

        if (suggested > 0)
        {
            parts.Add($"including {Number(suggested)} suggested {(suggested == 1 ? "line" : "lines")}");
        }

        if (matches > 0)
        {
            parts.Add($"match {Number(matches)}");
        }

        if (leftOut > 0)
        {
            parts.Add($"leave out {Number(leftOut)}");
        }

        return parts.Count == 0 ? null : Capitalise(string.Join(", ", parts));
    }

    /// <summary>
    /// What was decided: "41 payments recorded, 3 matched, 2 left out, 12 imported before". Null for nothing.
    /// </summary>
    public static string? Decided(int payments, int matches, int leftOut, int imported = 0)
    {
        List<string> parts = [];
        if (payments > 0)
        {
            parts.Add($"{Number(payments)} {(payments == 1 ? "payment" : "payments")} recorded");
        }

        if (matches > 0)
        {
            parts.Add($"{Number(matches)} matched");
        }

        if (leftOut > 0)
        {
            parts.Add($"{Number(leftOut)} left out");
        }

        if (imported > 0)
        {
            parts.Add($"{Number(imported)} imported before");
        }

        return parts.Count == 0 ? null : $"{string.Join(", ", parts)}.";
    }

    /// <summary>What confirming leaves to decide, or null for nothing.</summary>
    public static string? Left(int count) => count switch
    {
        0 => null,
        1 => "1 row still needs you and stays here.",
        _ => $"{Number(count)} rows still need you and stay here."
    };

    /// <summary>Why rows of a year have nowhere to go: it has no budget, or a budget with nothing that suits them.</summary>
    public static string BudgetGap(int year, bool hasBudget, bool isIncome, int count)
    {
        string rows = count == 1 ? "1 row has" : $"{Number(count)} rows have";

        return hasBudget
            ? $"Your {Number(year)} budget has no {(isIncome ? "income" : "expense")} lines yet, so {rows} nowhere to go. Add the lines you need, then come back."
            : $"There is no {Number(year)} budget yet, so {rows} nowhere to go. Create it, then come back.";
    }

    /// <summary>A year, such as "2026".</summary>
    public static string Year(int year) => Number(year);

    /// <summary>What an account still has to bring before a month is covered.</summary>
    public static string Waiting(UncoveredAccount account, string member, int month)
    {
        string layout = Layout(account.Layout).ToLowerInvariant();
        string name = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);

        return account.IsImported
            ? $"Waiting for {member}'s {layout} statement for {name} to be finished."
            : $"Waiting for a {layout} statement from {member} that covers all of {name}.";
    }

    /// <summary>The link to a year's budget.</summary>
    public static string OpenBudget(int year) => $"Open the {Number(year)} budget";

    /// <summary>A category that is picked because no line of it fits.</summary>
    public static string Unsorted(string category) => $"{category} (unsorted)";

    /// <summary>A day without its year, for something close to the row: "18 Nov".</summary>
    public static string ShortDate(DateOnly date) => date.ToString("d MMM", CultureInfo.InvariantCulture);

    /// <summary>A row's date, or its day and month while its year isn't known. Empty for an unread row.</summary>
    public static string RowDate(StatementRow row)
    {
        if (row.Date is { } date)
        {
            return Date(date);
        }

        // Any leap year does: only the day and month show
        return row.PrintedDay is MonthAndDay day && day.In(2024) is { } printed
            ? printed.ToString("d MMM", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    private static string Number(int count) => count.ToString(CultureInfo.InvariantCulture);

    private static string Capitalise(string text) => $"{char.ToUpperInvariant(text[0])}{text[1..]}";

    private static string Date(DateOnly date) => date.ToString(FullDate, CultureInfo.InvariantCulture);
}
