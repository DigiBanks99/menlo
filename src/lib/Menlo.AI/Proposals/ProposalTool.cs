using Menlo.AI.Analysis;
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
/// <param name="lookups">What the payers-of-a-line lookups of this run showed. A change of who pays is refused unless the
/// payers it names came from one; without it, none are accepted.</param>
public sealed class ProposalTool(ProposalCheck check, IReadOnlyDictionary<string, LineId> lines, PayerLookups? lookups = null)
{
    private readonly PayerLookups _lookups = lookups ?? new PayerLookups();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new VarianceBandJsonConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Gets the tool's functions, for the agent to call.
    /// </summary>
    public IReadOnlyList<AIFunction> Functions =>
    [
        AIFunctionFactory.Create(FollowLine, "follow_line"),
        AIFunctionFactory.Create(CutLine, "cut_line"),
        AIFunctionFactory.Create(PauseLine, "pause_line"),
        AIFunctionFactory.Create(ChangePayers, "change_payers"),
        AIFunctionFactory.Create(MoveMoney, "move_money")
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

    /// <summary>
    /// Proposes who pays for a line, and their shares, from a month.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <param name="fromMonth">The month, 1 to 12, the split starts in.</param>
    /// <param name="payers">The payers, by name, with whole percentage shares that add up to 100.</param>
    /// <param name="reason">Why, in a sentence.</param>
    /// <returns>JSON: accepted with the new payers and the resulting nets, or refused with why.</returns>
    [Description("Propose changing who pays for a line from a month onwards. Read the line's payers with line_payers first, and name only members it showed. Shares are whole percentages that must add up to 100. Planned amounts don't change. Answers with the new payers and every net, or why it is refused.")]
    public string ChangePayers(
        [Description("The line key, such as L1")] string line,
        [Description("The month, 1 to 12, the split starts in")] int fromMonth,
        [Description("The payers: member name and percentage share, adding up to 100")] IReadOnlyList<PayerShare> payers,
        [Description("Why, in a sentence")] string reason)
    {
        if (payers is null || payers.Count == 0)
        {
            return Serialize(new Refused("refused", RefusalReason.InvalidPayers, "A line needs at least one payer."));
        }

        return PayersAnswer(
            line,
            payers.Select(p => p.Member),
            (id, named) => check.ChangePayers(id, fromMonth, [.. payers.Select((p, i) => new Payer(named[i], p.Percent))], reason));
    }

    /// <summary>
    /// Proposes moving part of one member's share of a line to another member, from a month.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <param name="fromMonth">The month, 1 to 12, the new split starts in.</param>
    /// <param name="giver">The member who pays less, by name.</param>
    /// <param name="taker">The member who pays more, by name.</param>
    /// <param name="percent">The percentage points that move.</param>
    /// <param name="reason">Why, in a sentence.</param>
    /// <returns>JSON: accepted with the new payers and the resulting nets, or refused with why.</returns>
    [Description("Propose moving money between members: some percentage points of one payer's share of a line go to another member from a month onwards. Read the line's payers with line_payers first, and name only members it showed. The new split is worked out for you. Answers with the new payers and every net, or why it is refused.")]
    public string MoveMoney(
        [Description("The line key, such as L1")] string line,
        [Description("The month, 1 to 12, the new split starts in")] int fromMonth,
        [Description("The member who pays less, who pays the line in that month")] string giver,
        [Description("The member who pays more")] string taker,
        [Description("The percentage points that move, from 1 to the giver's share")] int percent,
        [Description("Why, in a sentence")] string reason) =>
        PayersAnswer(
            line,
            [giver, taker],
            (id, named) => check.MoveMoney(id, fromMonth, named[0], named[1], percent, reason));

    private string PayersAnswer(
        string key,
        IEnumerable<string> memberNames,
        Func<LineId, IReadOnlyList<UserId>, CSharpFunctionalExtensions.Result<CheckedCandidate, CandidateRefusal>> run)
    {
        if (!lines.TryGetValue(key?.Trim() ?? string.Empty, out LineId id))
        {
            return Serialize(new Refused("refused", RefusalReason.UnknownLine, $"There is no line {key}. Use one of the keys you were given."));
        }

        // The pre-use hook: the payers must come from a payers-of-a-line lookup in this run
        if (!_lookups.WasLookedUp(id))
        {
            return Serialize(new Refused("refused", RefusalReason.PayersNotLookedUp, $"Call line_payers for {key} first, and use the members it shows."));
        }

        List<UserId> named = [];
        foreach (string name in memberNames)
        {
            KeyValuePair<UserId, string> member = check.Members.FirstOrDefault(m => string.Equals(m.Value, name?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (member.Value is null)
            {
                return Serialize(new Refused("refused", RefusalReason.UnknownMember, $"{name} isn't a member of the household. Use the names line_payers showed."));
            }

            if (!_lookups.WasShown(id, member.Key))
            {
                return Serialize(new Refused("refused", RefusalReason.PayersNotLookedUp, $"{member.Value} wasn't shown by line_payers for {key}. Name only members it showed."));
            }

            named.Add(member.Key);
        }

        CSharpFunctionalExtensions.Result<CheckedCandidate, CandidateRefusal> result = run(id, named);
        return result.IsSuccess ? Serialize(ToAnswer(result.Value)) : Serialize(new Refused("refused", result.Error.Reason, result.Error.Message));
    }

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
            candidate.KeepsEveryNetAboveZero,
            candidate.PayersBefore?.Select(p => new Share(p.Name, p.Percent)).ToList(),
            candidate.PayersAfter?.Select(p => new Share(p.Name, p.Percent)).ToList());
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
        bool EveryNetAtOrAboveZero,
        IReadOnlyList<Share>? PayersBefore,
        IReadOnlyList<Share>? PayersAfter);

    private sealed record Share(string Member, int Percent);
}

/// <summary>
/// A payer's name and whole-percentage share, as the model names them.
/// </summary>
/// <param name="Member">The member's name, as line_payers showed it.</param>
/// <param name="Percent">Their share of the line, from 1 to 100.</param>
public sealed record PayerShare(string Member, int Percent);
