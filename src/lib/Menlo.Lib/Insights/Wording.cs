using Menlo.Lib.Budget;
using System.Globalization;

namespace Menlo.Lib.Insights;

/// <summary>
/// How insights write amounts, percentages and months.
/// </summary>
internal static class Wording
{
    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = "\u00a0", NumberDecimalSeparator = "." };

    public static string Rand(decimal amount) => "R\u00a0" + Math.Round(amount, MidpointRounding.AwayFromZero).ToString("N0", Numbers);

    public static string Percent(decimal percent) => $"{percent.ToString("0.#", CultureInfo.InvariantCulture)}%";

    public static string Month(DateOnly? month, int year) => month is { } date
        ? date.Year == year ? Month(date.Month) : $"{Month(date.Month)} {date.Year.ToString(CultureInfo.InvariantCulture)}"
        : throw new ArgumentNullException(nameof(month));

    public static string Month(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);

    /// <summary>Writes the amounts in a text as Menlo does, so that none is broken over two lines.</summary>
    public static string KeepTogether(string text) =>
        Figure.Written.Replace(text, match => match.Groups["rand"].Success ? string.Join('\u00a0', match.Value.Split(' ')) : match.Value);

    // "June to August", or "December to February" across the end of the year
    public static string Months(IReadOnlyList<int> months)
    {
        List<(int First, int Last)> runs = [];
        foreach (int month in months)
        {
            if (runs.Count > 0 && runs[^1].Last == month - 1)
            {
                runs[^1] = (runs[^1].First, month);
            }
            else
            {
                runs.Add((month, month));
            }
        }

        if (runs is [(1, var last), .., (var first, PlanCalculator.MonthsInYear)] and { Count: > 1 })
        {
            runs = [.. runs[1..^1], (first, last)];
        }

        List<string> names = [.. runs.Select(run => run.First == run.Last ? Month(run.First) : $"{Month(run.First)} to {Month(run.Last)}")];
        return names.Count == 1 ? names[0] : $"{string.Join(", ", names[..^1])} and {names[^1]}";
    }
}
