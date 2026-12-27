using Menlo.Lib.Statements.ValueObjects;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Menlo.Api.Statements;

/// <summary>
/// Reads the dates a statement prints: a day and month on a row, and a full date elsewhere.
/// </summary>
internal static partial class StatementDates
{
    private const string MonthPattern =
        "jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sept?(?:ember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?";

    private const string FullDatePattern =
        $@"(?:\d{{1,2}}\s*(?:{MonthPattern})\s*\d{{4}}|\d{{4}}[/-]\d{{2}}[/-]\d{{2}}|\d{{1,2}}/\d{{1,2}}/\d{{4}})";

    private static readonly string[] MonthNames =
        ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    [GeneratedRegex($@"^(?<day>\d{{1,2}})\s*(?<month>{MonthPattern})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DayAndMonth();

    [GeneratedRegex($@"^(?<day>\d{{1,2}})\s*(?<month>{MonthPattern})\s*(?<year>\d{{4}})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedDate();

    /// <summary>Two full dates with "to" or a dash between them.</summary>
    [GeneratedRegex(
        $@"(?<!\d)(?<first>{FullDatePattern})\s*(?:to|-|–|—)\s*(?<last>{FullDatePattern})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex Range();

    /// <summary>
    /// Reads a day and month, such as <c>05 Dec</c>, or null when the text isn't one.
    /// </summary>
    public static MonthAndDay? ParseDay(string text)
    {
        Match match = DayAndMonth().Match(text);
        if (!match.Success)
        {
            return null;
        }

        MonthAndDay day = new(MonthOf(match), int.Parse(match.Groups["day"].ValueSpan, CultureInfo.InvariantCulture));

        // A leap year has every day there is
        return day.In(2024) is null ? null : day;
    }

    /// <summary>
    /// Reads a full date: <c>5 December 2026</c>, <c>2026/12/05</c>, <c>2026-12-05</c> or <c>05/12/2026</c>.
    /// </summary>
    public static DateOnly? ParseDate(string text)
    {
        Match named = NamedDate().Match(text);
        if (named.Success)
        {
            int year = int.Parse(named.Groups["year"].ValueSpan, CultureInfo.InvariantCulture);
            int day = int.Parse(named.Groups["day"].ValueSpan, CultureInfo.InvariantCulture);
            return year == 0 ? null : new MonthAndDay(MonthOf(named), day).In(year);
        }

        return DateOnly.TryParseExact(
            text,
            ["yyyy/MM/dd", "yyyy-MM-dd", "d/M/yyyy"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateOnly date)
            ? date
            : null;
    }

    private static int MonthOf(Match match) =>
        Array.IndexOf(MonthNames, match.Groups["month"].Value[..3].ToLowerInvariant()) + 1;
}
