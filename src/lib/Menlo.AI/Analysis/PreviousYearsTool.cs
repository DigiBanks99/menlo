using Menlo.Lib.Budget;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.AI.Analysis;

/// <summary>
/// The tool the analysis agent reads a line's previous years with: what each earlier year planned and what was paid on the
/// line, month by month. The model names lines by the short keys (L1, L2) it was offered, and every figure comes from the
/// line's history, so the model never does arithmetic. A line with too little history says so.
/// </summary>
/// <param name="histories">The history of each line the agent was offered, by key.</param>
public sealed class PreviousYearsTool(IReadOnlyDictionary<string, LineHistory> histories)
{
    /// <summary>
    /// The number of years back the tool answers with when the agent doesn't say.
    /// </summary>
    public const int DefaultYearsBack = 3;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Gets the tool's function, for the agent to call.
    /// </summary>
    public AIFunction Function => AIFunctionFactory.Create(PreviousYears, "previous_years");

    /// <summary>
    /// Reads a line's previous years.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <param name="yearsBack">How many years back to read, nearest first.</param>
    /// <returns>JSON: each year's planned and actual figures for the twelve months, or what is missing.</returns>
    [Description("Read a line's previous years: for each year back, nearest first, what the line planned and what was paid on it for each of the twelve months, January first. An actual of null means nothing was recorded that month. Says so when the line has too few earlier years. Figures are in rand.")]
    public string PreviousYears(
        [Description("The line key, such as L1")] string line,
        [Description("How many years back to read, at least 1; 3 when not given")] int yearsBack = DefaultYearsBack)
    {
        string key = line?.Trim() ?? string.Empty;
        if (!histories.TryGetValue(key, out LineHistory? history))
        {
            return Serialize(new Answer("unknownLine", key, yearsBack, [], $"There is no line {line}. Use one of the keys you were given."));
        }

        if (yearsBack < 1)
        {
            return Serialize(new Answer("invalid", key, yearsBack, [], "Ask for at least 1 year back."));
        }

        List<YearFigures> years =
        [
            .. history.PreviousYears.Take(yearsBack).Select(y => new YearFigures(
                y.Year,
                y.Name,
                [.. y.Months.Select(m => new MonthFigures(m.Month, m.Planned.Amount, m.Actual?.Amount))]))
        ];

        if (years.Count == 0)
        {
            return Serialize(new Answer("noHistory", key, yearsBack, [], $"{key} has no earlier years: it was never copied from an earlier budget."));
        }

        return years.Count < yearsBack
            ? Serialize(new Answer("short", key, yearsBack, years, $"{key} has only {years.Count} earlier {(years.Count == 1 ? "year" : "years")}, fewer than the {yearsBack} asked for."))
            : Serialize(new Answer("ok", key, yearsBack, years, null));
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    private sealed record MonthFigures(int Month, decimal Planned, decimal? Actual);

    private sealed record YearFigures(int Year, string Name, IReadOnlyList<MonthFigures> Months);

    private sealed record Answer(string Status, string Line, int YearsAsked, IReadOnlyList<YearFigures> Years, string? Message);
}
