using CSharpFunctionalExtensions;
using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.AI.Services;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.AI.Analysis;

/// <summary>
/// What the analysis agent works on: a year's budget with what was paid, who the members are, each line's earlier years
/// and what the rules found. The agent reads figures from its tools, which read from these.
/// </summary>
/// <param name="Budget">The year's budget.</param>
/// <param name="CurrentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
/// <param name="Actuals">What the year's payments add up to.</param>
/// <param name="MemberActuals">What the year's payments add up to, by member.</param>
/// <param name="Members">The members, by name, whose nets are read.</param>
/// <param name="Histories">Each line's history, for the lines that have one read. A line with none has no earlier years.</param>
/// <param name="Findings">What the rules pass found, which the agent may explain but not repeat.</param>
public sealed record YearAnalysisInput(
    BudgetAggregate Budget,
    DateOnly CurrentMonth,
    Actuals Actuals,
    MemberActuals MemberActuals,
    IReadOnlyDictionary<UserId, string> Members,
    IReadOnlyDictionary<LineId, LineHistory> Histories,
    IReadOnlyList<Finding> Findings);

/// <summary>
/// A net the analysis says goes negative.
/// </summary>
/// <param name="Net">The name of the member whose net it is, or the household's.</param>
/// <param name="Month">The first month it goes negative.</param>
/// <param name="Reason">Why, in a sentence.</param>
public sealed record NegativeNet(string Net, int Month, string Reason);

/// <summary>
/// A line the analysis says is behind a problem, or has room.
/// </summary>
/// <param name="LineId">The line.</param>
/// <param name="Reason">Why, in a sentence.</param>
public sealed record LineNote(LineId LineId, string Reason);

/// <summary>
/// What the analysis agent made of a year: analysis only, with no suggestion in it. The whole-year breakdown is read from
/// the budget by code, not copied from the model, and every figure the agent mentions came from a tool.
/// </summary>
/// <param name="WholeYear">Every net, for each month of the year.</param>
/// <param name="NegativeNets">Which nets go negative, and when.</param>
/// <param name="Causes">Which lines cause it.</param>
/// <param name="RoomToCut">Which lines marked can be cut have room.</param>
public sealed record YearAnalysis(
    YearNets WholeYear,
    IReadOnlyList<NegativeNet> NegativeNets,
    IReadOnlyList<LineNote> Causes,
    IReadOnlyList<LineNote> RoomToCut);

/// <summary>
/// Pass 2: the analysis agent. It works out where a year's budget stands with three tools: a line over a period against
/// plan, a line's previous years and the whole year with every net. It chooses which to call, in what order and how often,
/// from the default flow in its instructions, but the whole-year tool is refused until it has read a line and a line's
/// previous years, and there is no analysis unless it read the whole year. The tools do the arithmetic, so the model only
/// interprets. The reply is shaped by a JSON schema that limits every answer to a line or net it was offered, then
/// validated. Nothing is logged: budgets are private.
/// </summary>
/// <remarks>
/// The run holds the model gate from start to finish, and the timeout starts once it is through. It is built on Agent
/// Framework over the chat client, with function invocation capped at <see cref="AiSettings.AnalysisMaxIterations"/>.
/// </remarks>
public sealed class AnalysisAgent(
    IChatClient chat,
    IModelGate gate,
    IOptions<AiSettings> settings,
    ILogger<AnalysisAgent> logger)
{
    internal const string SchemaName = "year_analysis";
    internal const string AgentName = "budget-analyst";

    internal const string Instructions =
        "You are the analyst of a household budget for one year. You work out where the budget stands, and you analyse only: " +
        "never suggest a change, and never do arithmetic. Every figure you use comes from a tool.\n" +
        "Lines are named by keys (L1, L2, ...) and are read with line_over_period (a line's months against plan, from one " +
        "month to another) and previous_years (what a line planned and was paid in earlier years). whole_year gives every " +
        "net, income less expenses, for each month.\n" +
        "Suggested flow, which you may depart from, and you may look further back when it helps:\n" +
        "1. Start with the lines the rules found something about, and any line that matters to the nets (rent or bond, " +
        "food, school, anything large or variable).\n" +
        "2. Read each of them with line_over_period for the whole year, then with previous_years.\n" +
        "3. Read whole_year. It is refused until you have used line_over_period and previous_years at least once each.\n" +
        "4. Answer.\n" +
        "Finding seasonal trends: compare a line's months this year with the same months in the previous years. A rise that " +
        "comes back in the same months every year, such as school fees in January, winter electricity or December spending, " +
        "is seasonal: it explains a month that runs over, and it is not a reason to think the line is out of control. A rise " +
        "that is in this year only is a change. A line with fewer than three earlier years gives a weak signal: say so in the " +
        "reason, and call previous_years with a larger yearsBack if the line has more.\n" +
        "Answer with JSON only:\n" +
        "- negativeNets: each net (by name) that goes below zero in some month, with the first open month it does and a " +
        "short reason that names what drives it. Use the first negative month whole_year gave. Leave it empty when no net goes " +
        "below zero.\n" +
        "- causes: the lines (L1, L2, ...) behind each problem you found, each with a short reason.\n" +
        "- roomToCut: lines marked CAN BE CUT that have room to be cut, each with a short reason. Only lines marked " +
        "CAN BE CUT may appear.";

    private readonly bool _enableThinking = settings.Value.EnableThinking;
    private readonly TimeSpan _timeout = settings.Value.AnalysisTimeout;
    private readonly int _maxIterations = settings.Value.AnalysisMaxIterations;

    /// <summary>
    /// Runs the agent over a year.
    /// </summary>
    /// <param name="input">The budget and what the agent may read of it.</param>
    /// <param name="cancellationToken">A token to cancel the run.</param>
    /// <returns>The analysis, or why the pass failed.</returns>
    public async Task<Result<YearAnalysis, ModelPassError>> AnalyseAsync(YearAnalysisInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        List<Line> lines = LineKeys.Order(input.Budget);
        Dictionary<string, LineId> keys = LineKeys.ByKey(lines);
        Dictionary<string, LineHistory> histories = lines.Select((line, index) => (line, index)).ToDictionary(
            x => $"L{x.index + 1}",
            x => input.Histories.TryGetValue(x.line.Id, out LineHistory? history)
                ? history
                : new LineHistory([LineYear.Of(input.Budget.Year, x.line, input.Actuals)]));
        List<string> netNames = [.. YearNets.Read(input.Budget, input.CurrentMonth, input.MemberActuals, input.Members).Nets.Select(n => n.Name)];

        ToolOrder order = new();
        List<AITool> tools =
        [
            order.Record(new LinePeriodTool(input.Budget, input.CurrentMonth, input.Actuals, keys).Function, ToolOrder.LineRead),
            order.Record(new PreviousYearsTool(histories).Function, ToolOrder.HistoryRead),
            order.GuardWholeYear(new YearViewTool(input.Budget, input.CurrentMonth, input.MemberActuals, input.Members).Function)
        ];

        ChatOptions chatOptions = LlamaChatOptions.Create(_enableThinking);
        chatOptions.Tools = tools;
        chatOptions.ResponseFormat = ChatResponseFormat.ForJsonSchema(
            BuildSchema(netNames, lines), SchemaName, "An analysis of a budget year: which nets go negative, and which lines matter.");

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
                BuildPrompt(input, lines, netNames),
                session: null,
                new ChatClientAgentRunOptions(chatOptions),
                timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.AnalysisTimedOut(input.Budget.Year, _timeout);
            return new ModelPassError(ModelPassFailure.TimedOut);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.AnalysisModelUnavailable(ex, input.Budget.Year);
            return new ModelPassError(ModelPassFailure.Unavailable);
        }

        // No analysis of a year the agent didn't read whole, however sure the reply sounds
        if (!order.WholeYearRead)
        {
            logger.AnalysisWithoutWholeYear(input.Budget.Year);
            return new ModelPassError(ModelPassFailure.Invalid);
        }

        YearNets wholeYear = YearNets.Read(input.Budget, input.CurrentMonth, input.MemberActuals, input.Members);
        if (Parse(response.Text, wholeYear, lines) is not { } analysis)
        {
            logger.AnalysisNotInStructure(input.Budget.Year);
            return new ModelPassError(ModelPassFailure.Invalid);
        }

        return analysis;
    }

    internal static string BuildPrompt(YearAnalysisInput input, IReadOnlyList<Line> lines, IReadOnlyList<string> netNames)
    {
        StringBuilder text = new();
        text.Append("Analyse the budget for ").Append(input.Budget.Year).Append(". The current month is ")
            .Append(input.CurrentMonth.Month).Append(".\n\nNets:\n");
        foreach (string net in netNames)
        {
            text.Append("- ").Append(net).Append('\n');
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

        if (input.Findings.Count > 0)
        {
            text.Append("\nWhat the rules found:\n");
            foreach (Finding finding in input.Findings)
            {
                int index = IndexOf(lines, finding.LineId);
                text.Append(index >= 0 ? $"L{index + 1}" : finding.LineName).Append(": ").Append(finding.Reason).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The schema of the reply: nets are the names offered, lines are the keys offered, and only a line that can be cut may
    /// be named as having room.
    /// </summary>
    internal static JsonElement BuildSchema(IReadOnlyList<string> netNames, IReadOnlyList<Line> lines)
    {
        JsonObject Entry(JsonNode key, string keyName, JsonObject? extra = null)
        {
            JsonObject properties = new() { [keyName] = key };
            if (extra is not null)
            {
                foreach ((string name, JsonNode? value) in extra)
                {
                    properties[name] = value?.DeepClone();
                }
            }

            properties["reason"] = new JsonObject { ["type"] = "string" };
            return new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = properties,
                    ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Key)]),
                    ["additionalProperties"] = false
                }
            };
        }

        JsonObject Enum(IEnumerable<string> values) => new() { ["enum"] = new JsonArray([.. values.Select(v => (JsonNode)v)]) };

        JsonObject negative = Entry(
            Enum(netNames),
            "net",
            new JsonObject { ["month"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 12 } });
        JsonObject causes = Entry(Enum(Enumerable.Range(1, lines.Count).Select(n => $"L{n}")), "line");
        JsonObject room = Entry(
            Enum(lines.Select((line, index) => (line, index)).Where(x => x.line.CanBeCut).Select(x => $"L{x.index + 1}")),
            "line");
        if (!lines.Any(l => l.CanBeCut))
        {
            // An enum can't be empty, and nothing can have room to be cut
            room["maxItems"] = 0;
            room["items"]!["properties"]!["line"] = new JsonObject { ["type"] = "string" };
        }

        JsonObject schema = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["negativeNets"] = negative, ["causes"] = causes, ["roomToCut"] = room },
            ["required"] = new JsonArray("negativeNets", "causes", "roomToCut"),
            ["additionalProperties"] = false
        };

        using JsonDocument document = JsonDocument.Parse(schema.ToJsonString());
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Turns the reply into an analysis. It is <see langword="null"/>, which fails the pass, when the reply isn't the JSON
    /// asked for, or names a net or line that wasn't offered, a month that isn't one, a line that can't be cut as having
    /// room, or gives no reason.
    /// </summary>
    internal static YearAnalysis? Parse(string reply, YearNets wholeYear, IReadOnlyList<Line> lines)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(reply, new JsonDocumentOptions { AllowTrailingCommas = true });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("negativeNets", out JsonElement nets) || nets.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("causes", out JsonElement causes) || causes.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("roomToCut", out JsonElement room) || room.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            List<NegativeNet> negative = [];
            foreach (JsonElement entry in nets.EnumerateArray())
            {
                if (!entry.TryGetProperty("month", out JsonElement month)
                    || month.ValueKind != JsonValueKind.Number
                    || !month.TryGetInt32(out int number)
                    || number is < 1 or > 12
                    || Text(entry, "net") is not { } name
                    || wholeYear.Nets.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } net
                    || Text(entry, "reason") is not { Length: > 0 } reason)
                {
                    return null;
                }

                negative.Add(new NegativeNet(net.Name, number, reason));
            }

            List<LineNote> causeNotes = [];
            foreach (JsonElement entry in causes.EnumerateArray())
            {
                if (Resolve(Text(entry, "line"), lines.Count) is not { } line || Text(entry, "reason") is not { Length: > 0 } reason)
                {
                    return null;
                }

                causeNotes.Add(new LineNote(lines[line].Id, reason));
            }

            List<LineNote> roomNotes = [];
            foreach (JsonElement entry in room.EnumerateArray())
            {
                if (Resolve(Text(entry, "line"), lines.Count) is not { } line
                    || !lines[line].CanBeCut
                    || Text(entry, "reason") is not { Length: > 0 } reason)
                {
                    return null;
                }

                roomNotes.Add(new LineNote(lines[line].Id, reason));
            }

            return new YearAnalysis(wholeYear, negative, causeNotes, roomNotes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;

    // "L3" with 5 lines offered is index 2
    private static int? Resolve(string? key, int count) =>
        key is { Length: > 1 }
        && char.ToUpperInvariant(key[0]) == 'L'
        && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
        && number >= 1 && number <= count
            ? number - 1
            : null;

    private static int IndexOf(IReadOnlyList<Line> lines, LineId id)
    {
        for (int index = 0; index < lines.Count; index++)
        {
            if (lines[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }
}

internal static partial class AnalysisAgentLog
{
    [LoggerMessage(LogLevel.Warning, "The year analysis for {Year} took longer than {Timeout}.")]
    public static partial void AnalysisTimedOut(this ILogger logger, int year, TimeSpan timeout);

    [LoggerMessage(LogLevel.Warning, "The model could not be asked for the year analysis for {Year}.")]
    public static partial void AnalysisModelUnavailable(this ILogger logger, Exception exception, int year);

    [LoggerMessage(LogLevel.Warning, "The agent answered the year analysis for {Year} without reading the whole year.")]
    public static partial void AnalysisWithoutWholeYear(this ILogger logger, int year);

    [LoggerMessage(LogLevel.Warning, "The agent's year analysis for {Year} was not in the structure asked for.")]
    public static partial void AnalysisNotInStructure(this ILogger logger, int year);
}
