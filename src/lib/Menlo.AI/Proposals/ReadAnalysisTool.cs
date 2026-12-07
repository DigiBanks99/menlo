using Menlo.AI.Analysis;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.AI.Proposals;

/// <summary>
/// The tool the proposal agent reads the analysis agent's work with: the whole-year breakdown of every net, which nets go
/// negative and when, which lines cause it and which have room to be cut, all from this run. Using it is what lets the
/// proposal tools through. Lines are named by the keys the agent was offered, and every figure comes from the analysis,
/// which came from code.
/// </summary>
/// <param name="analysis">The analysis of this run.</param>
/// <param name="lines">The lines the agent was offered, by key.</param>
/// <param name="names">The lines' names, by line.</param>
internal sealed class ReadAnalysisTool(YearAnalysis analysis, IReadOnlyDictionary<string, LineId> lines, IReadOnlyDictionary<LineId, string> names)
{
    internal const string Name = "read_analysis";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Gets the tool's function, for the agent to call.
    /// </summary>
    public AIFunction Function => AIFunctionFactory.Create(ReadAnalysis, Name);

    /// <summary>
    /// Reads the analysis.
    /// </summary>
    /// <returns>JSON: every net for each month, the nets that go negative, and the lines that cause it or have room.</returns>
    [Description("Read the analysis of this year's budget: every net, income less expenses, for each month with the first open month it goes below zero in, which nets go negative and why, which lines cause it, and which lines marked CAN BE CUT have room. Figures are in rand. Read it before you propose anything.")]
    public string ReadAnalysis() =>
        JsonSerializer.Serialize(
            new Answer(
                "ok",
                analysis.WholeYear.Year,
                analysis.WholeYear.FirstOpenMonth,
                [.. analysis.WholeYear.Nets.Select(n => new NetFigures(n.Name, n.Planned, n.FirstNegativeMonth))],
                [.. analysis.NegativeNets.Select(n => new Negative(n.Net, n.Month, n.Reason))],
                [.. analysis.Causes.Select(Note)],
                [.. analysis.RoomToCut.Select(Note)]),
            Json);

    private Noted Note(LineNote note) =>
        new(lines.FirstOrDefault(l => l.Value == note.LineId).Key ?? note.LineId.Value.ToString(),
            names.TryGetValue(note.LineId, out string? name) ? name : string.Empty,
            note.Reason);

    private sealed record NetFigures(string Net, IReadOnlyList<decimal> Planned, int? FirstNegativeMonth);

    private sealed record Negative(string Net, int Month, string Reason);

    private sealed record Noted(string Line, string Name, string Reason);

    private sealed record Answer(
        string Status,
        int Year,
        int FirstOpenMonth,
        IReadOnlyList<NetFigures> Nets,
        IReadOnlyList<Negative> NegativeNets,
        IReadOnlyList<Noted> Causes,
        IReadOnlyList<Noted> RoomToCut);
}
