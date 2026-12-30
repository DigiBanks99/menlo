using CSharpFunctionalExtensions;
using Menlo.AI.Analysis;
using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.AI.Services;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Menlo.AI.Proposals;

/// <summary>
/// What the proposal agent works on: the year the analysis agent looked at, and what it made of it.
/// </summary>
/// <param name="Year">The year's budget and what the agent may read of it.</param>
/// <param name="Analysis">What the analysis agent made of the year.</param>
public sealed record ProposalAgentInput(YearAnalysisInput Year, YearAnalysis Analysis);

/// <summary>
/// Pass 3: the proposal agent. It takes the analysis and builds candidates (follow, cut, pause as a dated change down and
/// back, who pays, and moving money between members) through the proposal tools. Each tool applies the candidate to the
/// plan preview through the check, and answers with the resulting bands and nets, or why it is refused, and the agent
/// reacts to that and corrects itself. It does no arithmetic and names lines and members only as it was offered them.
/// </summary>
/// <remarks>
/// The proposal tools are refused until the agent has read the analysis with <c>read_analysis</c>, and a change of who
/// pays until it has read the line's payers with <c>line_payers</c>. The candidates are the ones the check accepted, never
/// what the model says it did, so the result is exactly the checked outcomes. The run holds the model
/// gate from start to finish, and the timeout starts once it is through. Function invocation is capped at
/// <see cref="AiSettings.ProposalMaxIterations"/>. Nothing is logged of the budget: it is private.
/// </remarks>
public sealed class ProposalAgent(
    IChatClient chat,
    IModelGate gate,
    IOptions<AiSettings> settings,
    ILogger<ProposalAgent> logger)
{
    internal const string SchemaName = "proposal_summary";
    internal const string AgentName = "budget-proposer";

    internal const string Instructions =
        "You build suggestions for a household budget for one year, from an analysis of it. You never do arithmetic and you " +
        "never invent figures: the tools check every suggestion, work out the result and answer with it.\n" +
        "Lines are named by keys (L1, L2, ...) and members by name, as you were offered them.\n" +
        "Flow:\n" +
        "1. Call read_analysis first. Every other tool is refused until you have.\n" +
        "2. Aim to keep every line on plan and every net at zero or above, month by month. Suggest nothing when no net goes below zero.\n" +
        "3. Build suggestions with the tools. Each one answers with the line's band before and after and every net, or why it is refused:\n" +
        "   - follow_line: plan a line at what is being paid, from a month.\n" +
        "   - cut_line: plan a line marked CAN BE CUT lower, from a month.\n" +
        "   - pause_line: plan a line marked CAN BE CUT at nothing from one month, then back from a later month.\n" +
        "   - change_payers and move_money: change who pays a line. Call line_payers for the line first and name only members it showed.\n" +
        "4. A suggestion can change more than one line or payer by being several tool calls. Each one has its own reason, in a " +
        "sentence, that names why.\n" +
        "5. When a tool refuses, read why and correct yourself: use another month, another line or a smaller change, or dismiss it. " +
        "Do not repeat a refused call.\n" +
        "6. At most 3 suggestions are kept. Stop when every net is at zero or above, or when a tool says you have them.\n" +
        "Answer with JSON only: {\"summary\": \"one or two sentences on what you suggested, or why nothing\"}.";

    private readonly bool _enableThinking = settings.Value.EnableThinking;
    private readonly TimeSpan _timeout = settings.Value.ProposalTimeout;
    private readonly int _maxIterations = settings.Value.ProposalMaxIterations;

    /// <summary>
    /// Runs the agent over an analysed year.
    /// </summary>
    /// <param name="input">The year and its analysis.</param>
    /// <param name="cancellationToken">A token to cancel the run.</param>
    /// <returns>The candidates the check accepted, in order, which may be none, or why the pass failed.</returns>
    public async Task<Result<IReadOnlyList<CheckedCandidate>, ModelPassError>> ProposeAsync(ProposalAgentInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        YearAnalysisInput year = input.Year;

        List<Line> lines = LineKeys.Order(year.Budget);
        Dictionary<string, LineId> keys = LineKeys.ByKey(lines);
        Dictionary<LineId, string> names = lines.ToDictionary(l => l.Id, l => l.Name);

        ProposalCheck check = new(year.Budget, year.CurrentMonth, year.MemberActuals, year.Members);
        PayerLookups lookups = new();
        AnalysisRead read = new();
        List<AITool> tools =
        [
            read.Record(new ReadAnalysisTool(input.Analysis, keys, names).Function),
            new PayersTool(year.Budget, year.CurrentMonth, keys, year.Members, lookups).Function,
            .. new ProposalTool(check, keys, lookups).Functions.Select(read.Guard)
        ];

        ChatOptions chatOptions = LlamaChatOptions.Create(_enableThinking);
        chatOptions.Tools = tools;
        chatOptions.ResponseFormat = ChatResponseFormat.ForJsonSchema(BuildSchema(), SchemaName, "A short summary of the suggestions made.");

        // The cap is on the client the agent runs over, so it holds however the agent is run
        IChatClient capped = chat.AsBuilder()
            .UseFunctionInvocation(configure: invocation =>
            {
                invocation.MaximumIterationsPerRequest = _maxIterations;
                invocation.AllowConcurrentInvocation = false;
            })
            .Build();
        ChatClientAgent agent = new(capped, new ChatClientAgentOptions { Name = AgentName, ChatOptions = new ChatOptions { Instructions = Instructions } });

        // The timeout starts once the run is through the gate: waiting behind another call must not count against it
        using IDisposable lease = await gate.EnterAsync(cancellationToken);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        AgentResponse response;
        try
        {
            response = await agent.RunAsync(
                BuildPrompt(year, lines),
                session: null,
                new ChatClientAgentRunOptions(chatOptions),
                timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.ProposalsTimedOut(year.Budget.Year, _timeout);
            return new ModelPassError(ModelPassFailure.TimedOut);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.ProposalsModelUnavailable(ex, year.Budget.Year);
            return new ModelPassError(ModelPassFailure.Unavailable);
        }

        // No suggestions from an agent that never read the analysis, however sure the reply sounds
        if (!read.WasRead || !IsSummary(response.Text))
        {
            logger.ProposalsNotInStructure(year.Budget.Year);
            return new ModelPassError(ModelPassFailure.Invalid);
        }

        return Result.Success<IReadOnlyList<CheckedCandidate>, ModelPassError>([.. check.Accepted]);
    }

    internal static string BuildPrompt(YearAnalysisInput input, IReadOnlyList<Line> lines)
    {
        StringBuilder text = new();
        int firstOpen = BudgetCalendar.FirstOpenMonth(input.Budget.Year, input.CurrentMonth);
        text.Append("Build suggestions for the budget for ").Append(input.Budget.Year).Append(". The first month that can change is ")
            .Append(firstOpen).Append(".\n\nMembers:\n");
        foreach (string member in input.Members.Values.Order(StringComparer.OrdinalIgnoreCase))
        {
            text.Append("- ").Append(member).Append('\n');
        }

        text.Append("\nLines:\n");
        for (int index = 0; index < lines.Count; index++)
        {
            Line line = lines[index];
            text.Append('L').Append(index + 1).Append(": ").Append(line.Name).Append(" (")
                .Append(line.Direction == LineDirection.Income ? "income" : "expense").Append(", ")
                .Append(line.LineType.ToString().ToLowerInvariant())
                .Append(line.CanBeCut ? ", CAN BE CUT" : string.Empty).Append(")\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// The schema of the reply: a summary, so the run ends in words and the suggestions are the ones the check accepted.
    /// </summary>
    internal static JsonElement BuildSchema()
    {
        JsonObject schema = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["summary"] = new JsonObject { ["type"] = "string" } },
            ["required"] = new JsonArray("summary"),
            ["additionalProperties"] = false
        };

        using JsonDocument document = JsonDocument.Parse(schema.ToJsonString());
        return document.RootElement.Clone();
    }

    private static bool IsSummary(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(reply, new JsonDocumentOptions { AllowTrailingCommas = true });
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("summary", out JsonElement summary)
                && summary.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(summary.GetString());
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

internal static partial class ProposalAgentLog
{
    [LoggerMessage(LogLevel.Warning, "The proposals for {Year} took longer than {Timeout}.")]
    public static partial void ProposalsTimedOut(this ILogger logger, int year, TimeSpan timeout);

    [LoggerMessage(LogLevel.Warning, "The model could not be asked for the proposals for {Year}.")]
    public static partial void ProposalsModelUnavailable(this ILogger logger, Exception exception, int year);

    [LoggerMessage(LogLevel.Warning, "The agent's proposals for {Year} were not in the structure asked for.")]
    public static partial void ProposalsNotInStructure(this ILogger logger, int year);
}
