using CSharpFunctionalExtensions;
using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Menlo.Api.Budget;

/// <summary>
/// A line as the analysis sees it.
/// </summary>
/// <param name="Id">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="LineType">The line's type.</param>
/// <param name="CanBeCut">Whether the line is marked can be cut.</param>
/// <param name="Planned">What the line plans in each month, January first.</param>
public sealed record AnalysisLine(
    LineId Id,
    string Name,
    LineDirection Direction,
    LineType LineType,
    bool CanBeCut,
    IReadOnlyList<decimal> Planned);

/// <summary>
/// A member's planned net as the analysis sees it.
/// </summary>
/// <param name="Name">The member's name.</param>
/// <param name="NetPlanned">The member's net planned in each month, January first.</param>
public sealed record AnalysisNet(string Name, IReadOnlyList<decimal> NetPlanned);

/// <summary>
/// What the full-year analysis is asked about: the plan, who is left with what in each month, and what the rules found.
/// </summary>
/// <param name="Year">The budget year.</param>
/// <param name="CurrentMonth">The current month, from 1 to 12.</param>
/// <param name="Lines">The budget's lines.</param>
/// <param name="Nets">Each member's net, and the household's as the last.</param>
/// <param name="Findings">What the rules pass found, which the analysis may explain but not repeat.</param>
public sealed record YearAnalysisInput(
    int Year,
    int CurrentMonth,
    IReadOnlyList<AnalysisLine> Lines,
    IReadOnlyList<AnalysisNet> Nets,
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
/// What the model made of a year: analysis only, with no suggestion in it. Every figure it mentions comes from the
/// plan it was given; nothing here is arithmetic that rules need to trust.
/// </summary>
/// <param name="NegativeNets">Which nets go negative, and when.</param>
/// <param name="Causes">Which lines cause it.</param>
/// <param name="RoomToCut">Which lines marked can be cut have room.</param>
public sealed record YearAnalysis(
    IReadOnlyList<NegativeNet> NegativeNets,
    IReadOnlyList<LineNote> Causes,
    IReadOnlyList<LineNote> RoomToCut);

/// <summary>
/// The second pass of the agent: one model call over the whole budget.
/// </summary>
public interface IYearAnalyst
{
    /// <summary>
    /// Asks the model to analyse a year.
    /// </summary>
    /// <param name="input">The plan and the findings.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>The analysis, or why the pass failed.</returns>
    Task<Result<YearAnalysis, ModelPassError>> AnalyseAsync(YearAnalysisInput input, CancellationToken cancellationToken);
}

/// <summary>
/// Pass 2: asks the chat model to analyse the whole year at once. The prompt and the schema are here, with the Budget
/// feature. The model sees short keys (L1, N1), not ids, and the schema limits every answer to a key it was offered, so
/// it can't name a line that isn't there or ask for a cut on a line that can't be cut. It analyses and doesn't
/// suggest: candidates come in a later pass, and rules do the arithmetic. Nothing is logged: budgets are private.
/// </summary>
public sealed class YearAnalyst(
    IChatClient chat,
    IModelGate gate,
    IOptions<BudgetAgentOptions> options,
    ILogger<YearAnalyst> logger) : IYearAnalyst
{
    internal const string SchemaName = "year_analysis";

    internal const string Prompt =
        "You analyse the plan of a household budget for one year. Reply with JSON only. Analyse; do not suggest changes " +
        "and do not do arithmetic: use only the amounts you are given.\n" +
        "- negativeNets: each net (N1, N2, ...) that goes below zero in some month, with the first month (1-12) it does " +
        "and a short reason. Leave it empty when no net goes below zero.\n" +
        "- causes: the lines (L1, L2, ...) behind each problem you found, or behind a finding you were given, each with a " +
        "short reason.\n" +
        "- roomToCut: lines marked CAN BE CUT that have room to be cut, each with a short reason. Only lines marked " +
        "CAN BE CUT may appear.";

    private readonly TimeSpan _timeout = options.Value.PassTimeout;

    public async Task<Result<YearAnalysis, ModelPassError>> AnalyseAsync(YearAnalysisInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        ChatOptions chatOptions = new()
        {
            ResponseFormat = ChatResponseFormat.ForJsonSchema(
                BuildSchema(input), SchemaName, "An analysis of a budget year: which nets go negative, and which lines matter.")
        };

        // The timeout starts once the call is through the gate: waiting behind another call must not count against it
        using IDisposable lease = await gate.EnterAsync(cancellationToken);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        ChatResponse response;
        try
        {
            response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, BuildPrompt(input))], chatOptions, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("The year analysis for {Year} took longer than {Timeout}.", input.Year, _timeout);
            return new ModelPassError(ModelPassFailure.TimedOut);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The model could not be asked for the year analysis for {Year}.", input.Year);
            return new ModelPassError(ModelPassFailure.Unavailable);
        }

        if (Parse(response.Text, input) is not { } analysis)
        {
            logger.LogWarning("The model's year analysis for {Year} was not in the structure asked for.", input.Year);
            return new ModelPassError(ModelPassFailure.Invalid);
        }

        return analysis;
    }

    internal static string BuildPrompt(YearAnalysisInput input)
    {
        StringBuilder text = new(Prompt);
        text.Append("\n\nBudget year ").Append(input.Year).Append(", now month ").Append(input.CurrentMonth)
            .Append(". Amounts are in rand per month, January first.\n\nNets (income less expenses):\n");
        for (int index = 0; index < input.Nets.Count; index++)
        {
            text.Append('N').Append(index + 1).Append(": ").Append(input.Nets[index].Name).Append(": ")
                .Append(Amounts(input.Nets[index].NetPlanned)).Append('\n');
        }

        text.Append("\nLines:\n");
        for (int index = 0; index < input.Lines.Count; index++)
        {
            AnalysisLine line = input.Lines[index];
            text.Append('L').Append(index + 1).Append(": ").Append(line.Name).Append(" (")
                .Append(line.Direction == LineDirection.Income ? "income" : "expense").Append(", ")
                .Append(line.LineType.ToString().ToLowerInvariant())
                .Append(line.CanBeCut ? ", CAN BE CUT" : string.Empty).Append("): ")
                .Append(Amounts(line.Planned)).Append('\n');
        }

        if (input.Findings.Count > 0)
        {
            text.Append("\nWhat the rules found:\n");
            foreach (Finding finding in input.Findings)
            {
                int index = IndexOf(input.Lines, finding.LineId);
                text.Append(index >= 0 ? $"L{index + 1}" : finding.LineName).Append(": ").Append(finding.Reason).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The schema of the reply: nets and lines are the keys that were offered, and only a line that can be cut may be
    /// named as having room.
    /// </summary>
    internal static JsonElement BuildSchema(YearAnalysisInput input)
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

        JsonObject Enum(IEnumerable<string> keys) => new() { ["enum"] = new JsonArray([.. keys.Select(k => (JsonNode)k)]) };

        JsonObject negative = Entry(
            Enum(Enumerable.Range(1, input.Nets.Count).Select(n => $"N{n}")),
            "net",
            new JsonObject { ["month"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 12 } });
        JsonObject causes = Entry(Enum(Enumerable.Range(1, input.Lines.Count).Select(n => $"L{n}")), "line");
        JsonObject room = Entry(
            Enum(input.Lines.Select((line, index) => (line, index)).Where(x => x.line.CanBeCut).Select(x => $"L{x.index + 1}")),
            "line");
        if (!input.Lines.Any(l => l.CanBeCut))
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
    /// Turns the reply into an analysis. It is <see langword="null"/>, which fails the pass, when the reply isn't the
    /// JSON asked for, or names a net or line that wasn't offered, a month that isn't one, a line that can't be cut as
    /// having room, or gives no reason.
    /// </summary>
    internal static YearAnalysis? Parse(string reply, YearAnalysisInput input)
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
                    || Resolve(Text(entry, "net"), 'N', input.Nets.Count) is not { } net
                    || Text(entry, "reason") is not { Length: > 0 } reason)
                {
                    return null;
                }

                negative.Add(new NegativeNet(input.Nets[net].Name, number, reason));
            }

            List<LineNote> causeNotes = [];
            foreach (JsonElement entry in causes.EnumerateArray())
            {
                if (Resolve(Text(entry, "line"), 'L', input.Lines.Count) is not { } line || Text(entry, "reason") is not { Length: > 0 } reason)
                {
                    return null;
                }

                causeNotes.Add(new LineNote(input.Lines[line].Id, reason));
            }

            List<LineNote> roomNotes = [];
            foreach (JsonElement entry in room.EnumerateArray())
            {
                if (Resolve(Text(entry, "line"), 'L', input.Lines.Count) is not { } line
                    || !input.Lines[line].CanBeCut
                    || Text(entry, "reason") is not { Length: > 0 } reason)
                {
                    return null;
                }

                roomNotes.Add(new LineNote(input.Lines[line].Id, reason));
            }

            return new YearAnalysis(negative, causeNotes, roomNotes);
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
    private static int? Resolve(string? key, char prefix, int count) =>
        key is { Length: > 1 }
        && char.ToUpperInvariant(key[0]) == prefix
        && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
        && number >= 1 && number <= count
            ? number - 1
            : null;

    private static int IndexOf(IReadOnlyList<AnalysisLine> lines, LineId id)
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

    private static string Amounts(IReadOnlyList<decimal> amounts) =>
        string.Join(' ', amounts.Select(a => a.ToString("0.##", CultureInfo.InvariantCulture)));
}
