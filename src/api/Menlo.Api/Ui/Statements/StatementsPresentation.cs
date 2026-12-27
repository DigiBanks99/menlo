using Menlo.Lib.Budget;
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
    private const string FullDate = "d MMM yyyy";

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

    private static string Date(DateOnly date) => date.ToString(FullDate, CultureInfo.InvariantCulture);
}
