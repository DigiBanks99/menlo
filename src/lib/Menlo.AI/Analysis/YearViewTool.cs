using Menlo.Lib.Budget;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.AI.Analysis;

/// <summary>
/// The tool the analysis agent reads the whole year with: every member's net and the household's for each month, and the
/// first open month each goes below zero in. Every figure comes from the personal and household views, so the model never
/// does arithmetic.
/// </summary>
/// <param name="budget">The budget.</param>
/// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
/// <param name="actuals">What the year's payments add up to, by member.</param>
/// <param name="members">The members, by name, whose nets are read.</param>
public sealed class YearViewTool(
    Menlo.Lib.Budget.Entities.Budget budget,
    DateOnly currentMonth,
    MemberActuals actuals,
    IReadOnlyDictionary<UserId, string> members)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Gets the tool's function, for the agent to call.
    /// </summary>
    public AIFunction Function => AIFunctionFactory.Create(WholeYear, "whole_year");

    /// <summary>
    /// Reads every net for each month of the year.
    /// </summary>
    /// <returns>JSON: each net's planned and actual figures for the twelve months, January first.</returns>
    [Description("Read the whole year: every member's net and the household's, income less expenses, for each of the twelve months, January first, planned and with what was paid. Also the first open month each planned net goes below zero in. Figures are in rand.")]
    public string WholeYear()
    {
        YearNets year = YearNets.Read(budget, currentMonth, actuals, members);

        return JsonSerializer.Serialize(
            new Answer(
                "ok",
                year.Year,
                year.FirstOpenMonth,
                [.. year.Nets.Select(n => new NetFigures(n.Name, n.Planned, n.Actual, n.FirstNegativeMonth))]),
            Json);
    }

    private sealed record NetFigures(string Net, IReadOnlyList<decimal> Planned, IReadOnlyList<decimal> Actual, int? FirstNegativeMonth);

    private sealed record Answer(string Status, int Year, int FirstOpenMonth, IReadOnlyList<NetFigures> Nets);
}
