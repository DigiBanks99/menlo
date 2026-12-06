using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.AI.Proposals;

/// <summary>
/// The tool the proposal agent builds candidates with. It hands each follow, cut or pause to the check, which applies it
/// to the plan preview, and answers with the resulting bands and nets, or why it is refused so the agent can correct
/// itself. The model names lines by short keys (L1, L2) it was offered, so it can't name a line that isn't there, and it
/// never does arithmetic: every figure in an answer comes from the check.
/// </summary>
/// <param name="check">The check of the problem the agent is working on.</param>
/// <param name="lines">The lines the agent was offered, by key.</param>
public sealed class ProposalTool(ProposalCheck check, IReadOnlyDictionary<string, LineId> lines)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Gets the tool's functions, for the agent to call.
    /// </summary>
    public IReadOnlyList<AIFunction> Functions =>
    [
        AIFunctionFactory.Create(FollowLine, "follow_line"),
        AIFunctionFactory.Create(CutLine, "cut_line"),
        AIFunctionFactory.Create(PauseLine, "pause_line")
    ];

    /// <summary>
    /// Proposes a line be planned at what it is paid, from a month.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <param name="fromMonth">The month, 1 to 12, the amount starts in.</param>
    /// <param name="amount">What the line plans a month from then, in rand.</param>
    /// <param name="reason">Why, in a sentence.</param>
    /// <returns>JSON: accepted with the resulting bands and nets, or refused with why.</returns>
    [Description("Propose planning a line at an amount from a month onwards, to follow what is being paid. Answers with the resulting bands and every net, or why it is refused.")]
    public string FollowLine(
        [Description("The line key, such as L1")] string line,
        [Description("The month, 1 to 12, the amount starts in")] int fromMonth,
        [Description("What the line plans a month from then, in rand")] decimal amount,
        [Description("Why, in a sentence")] string reason) =>
        Answer(line, id => check.Follow(id, fromMonth, Rand(amount), reason));

    /// <summary>
    /// Proposes a line marked can be cut be planned lower, from a month.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <param name="fromMonth">The month, 1 to 12, the lower amount starts in.</param>
    /// <param name="amount">What the line plans a month from then, in rand.</param>
    /// <param name="reason">Why, in a sentence.</param>
    /// <returns>JSON: accepted with the resulting bands and nets, or refused with why.</returns>
    [Description("Propose cutting a line that is marked CAN BE CUT to a lower amount from a month onwards. Answers with the resulting bands and every net, or why it is refused.")]
    public string CutLine(
        [Description("The line key, such as L1")] string line,
        [Description("The month, 1 to 12, the lower amount starts in")] int fromMonth,
        [Description("What the line plans a month from then, in rand, below what it plans now")] decimal amount,
        [Description("Why, in a sentence")] string reason) =>
        Answer(line, id => check.Cut(id, fromMonth, Rand(amount), reason));

    /// <summary>
    /// Proposes a line marked can be cut be planned at nothing for some months, then back.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <param name="fromMonth">The month, 1 to 12, the line stops being planned in.</param>
    /// <param name="resumeMonth">The month, after fromMonth and at most 12, it is planned again in.</param>
    /// <param name="reason">Why, in a sentence.</param>
    /// <returns>JSON: accepted with the resulting bands and nets, or refused with why.</returns>
    [Description("Propose pausing a line that is marked CAN BE CUT: planned at nothing from one month, then back to what it planned in the resume month. Answers with the resulting bands and every net, or why it is refused.")]
    public string PauseLine(
        [Description("The line key, such as L1")] string line,
        [Description("The month, 1 to 12, the line stops being planned in")] int fromMonth,
        [Description("The month, after fromMonth, the line is planned again in")] int resumeMonth,
        [Description("Why, in a sentence")] string reason) =>
        Answer(line, id => check.Pause(id, fromMonth, resumeMonth, reason));

    private string Answer(string key, Func<LineId, CSharpFunctionalExtensions.Result<CheckedCandidate, CandidateRefusal>> run)
    {
        if (!lines.TryGetValue(key?.Trim() ?? string.Empty, out LineId id))
        {
            return Serialize(new Refused("refused", RefusalReason.UnknownLine, $"There is no line {key}. Use one of the keys you were given."));
        }

        CSharpFunctionalExtensions.Result<CheckedCandidate, CandidateRefusal> result = run(id);
        return result.IsSuccess ? Serialize(ToAnswer(result.Value)) : Serialize(new Refused("refused", result.Error.Reason, result.Error.Message));
    }

    private static Money Rand(decimal amount) => Money.Create(amount, PlanCalculator.Currency).Value;

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    private AcceptedAnswer ToAnswer(CheckedCandidate candidate)
    {
        LineOutcome line = candidate.Line;
        return new AcceptedAnswer(
            "accepted",
            candidate.Number,
            candidate.Kind,
            ProposalCheck.MaxCandidates - check.Accepted.Count,
            candidate.Steps.Select(s => new Step(s.Month, s.Amount.Amount)).ToList(),
            new LineFigures(Key(line.LineId), line.LineName, line.MonthStart, line.PlannedBefore, line.PlannedAfter, line.BandBefore, line.BandAfter),
            candidate.Nets.Select(n => new NetFigures(n.Name, n.Planned, n.FirstNegativeMonth)).ToList(),
            candidate.KeepsEveryNetAboveZero);
    }

    private string Key(LineId id) => lines.FirstOrDefault(l => l.Value == id).Key ?? id.Value.ToString();

    private sealed record Refused(string Status, RefusalReason Reason, string Message);

    private sealed record Step(int Month, decimal Amount);

    private sealed record LineFigures(string Line, string Name, int Month, decimal PlannedBefore, decimal PlannedAfter, VarianceBand BandBefore, VarianceBand BandAfter);

    private sealed record NetFigures(string Net, IReadOnlyList<decimal> Planned, int? FirstNegativeMonth);

    private sealed record AcceptedAnswer(
        string Status,
        int Candidate,
        CandidateKind Kind,
        int CandidatesLeft,
        IReadOnlyList<Step> Steps,
        LineFigures Line,
        IReadOnlyList<NetFigures> Nets,
        bool EveryNetAtOrAboveZero);
}
