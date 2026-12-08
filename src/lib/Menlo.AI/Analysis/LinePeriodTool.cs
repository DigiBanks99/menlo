using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.AI.Analysis;

/// <summary>
/// The tool the analysis agent reads a line over a period with: the line's planned, actual, variance and band for each
/// month from one month to another. The model names lines by short keys (L1, L2) it was offered, and every figure in an
/// answer comes from the month table, so it never does arithmetic.
/// </summary>
/// <param name="budget">The budget.</param>
/// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
/// <param name="actuals">What the year's payments add up to.</param>
/// <param name="lines">The lines the agent was offered, by key.</param>
public sealed class LinePeriodTool(
    Menlo.Lib.Budget.Entities.Budget budget,
    DateOnly currentMonth,
    Actuals actuals,
    IReadOnlyDictionary<string, LineId> lines)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new VarianceBandJsonConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Gets the tool's function, for the agent to call.
    /// </summary>
    public AIFunction Function => AIFunctionFactory.Create(LineOverPeriod, "line_over_period");

    /// <summary>
    /// Reads a line's figures for each month of a period.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <param name="fromMonth">The first month, 1 to 12.</param>
    /// <param name="toMonth">The last month, from fromMonth to 12.</param>
    /// <returns>JSON: the line and its months, or why it can't be read.</returns>
    [Description("Read a line over a period: for each month from one to another, what it planned, what was paid, the variance and the band (onPlan, better, worse, wellWorse, notKnown). Figures are in rand.")]
    public string LineOverPeriod(
        [Description("The line key, such as L1")] string line,
        [Description("The first month, 1 to 12")] int fromMonth,
        [Description("The last month, from fromMonth to 12")] int toMonth)
    {
        string key = line?.Trim() ?? string.Empty;
        if (!lines.TryGetValue(key, out LineId id))
        {
            return Serialize(new Refused("refused", $"There is no line {line}. Use one of the keys you were given."));
        }

        LinePeriod? period = LinePeriod.Read(budget, id, fromMonth, toMonth, currentMonth, actuals);
        if (period is null)
        {
            return Serialize(new Refused("refused", "The months must be from 1 to 12, and toMonth can't be before fromMonth."));
        }

        return Serialize(new Answer(
            "ok",
            key,
            period.Name,
            period.Direction,
            period.LineType,
            period.CanBeCut,
            period.Year,
            period.Months.Select(m => new Figures(m.Month, m.State, m.Planned, m.Actual, m.IsStandIn ? true : null, m.Variance, m.Band)).ToList()));
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    private sealed record Refused(string Status, string Message);

    private sealed record Figures(int Month, BudgetMonthState State, decimal Planned, decimal? Actual, bool? StandIn, decimal? Variance, VarianceBand Band);

    private sealed record Answer(
        string Status,
        string Line,
        string Name,
        Menlo.Lib.Budget.Entities.LineDirection Direction,
        Menlo.Lib.Budget.Entities.LineType LineType,
        bool CanBeCut,
        int Year,
        IReadOnlyList<Figures> Months);
}
