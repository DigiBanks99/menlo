using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Menlo.AI.Services;

/// <summary>
/// Suggests budget lines for merchants with the chat model. The prompt and the schema are here, together, so they are
/// easy to tune. Nothing is logged: what a household buys is private.
/// </summary>
internal sealed class MerchantMapper(IChatClient chat, IOptions<AiSettings> settings, IModelGate gate) : IMerchantMapper
{
    internal const string SchemaName = "merchant_mapping";

    internal const string Prompt =
        "Sort payments from a South African bank statement onto the lines of a household budget. Reply with JSON only.\n" +
        "For each payment, in order, give its number as merchant, and as line the key of the budget line that payments " +
        "to that merchant are for, or \"unsorted\" if no line clearly fits or you don't know the merchant. Never guess.";

    private readonly bool _enableThinking = settings.Value.EnableThinking;
    private readonly TimeSpan _timeout = settings.Value.MappingTimeout;

    public async Task<IReadOnlyList<LineId?>> MapAsync(
        IReadOnlyList<string> merchants,
        IReadOnlyList<LineOption> lines,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(merchants);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(merchants.Count, IMerchantMapper.MaxMerchants);

        if (merchants.Count == 0 || lines.Count == 0)
        {
            // Nothing to choose from: no need to ask
            return new LineId?[merchants.Count];
        }

        ChatOptions options = LlamaChatOptions.Create(_enableThinking);
        options.ResponseFormat = ChatResponseFormat.ForJsonSchema(
            BuildSchema(lines.Count), SchemaName, "Which budget line each payment goes on.");

        // The timeout starts once the call is through the gate: waiting behind another call must not count against it
        using IDisposable lease = await gate.EnterAsync(cancellationToken);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        try
        {
            ChatResponse response = await chat.GetResponseAsync(
                [new ChatMessage(ChatRole.User, BuildPrompt(merchants, lines))], options, timeout.Token);
            return Parse(response.Text, merchants.Count, lines);
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The chat model did not answer within {_timeout}.", ex);
        }
    }

    internal static string BuildPrompt(IReadOnlyList<string> merchants, IReadOnlyList<LineOption> lines)
    {
        StringBuilder text = new StringBuilder(Prompt)
            .Append("\n\nBudget lines:\n")
            .AppendOptions(OptionKeys.Line, lines.Select(line => line.Path))
            .Append("\nPayments:\n");
        foreach ((int index, string merchant) in merchants.Index())
        {
            text.Append(index + 1).Append(": ").Append(merchant.Trim()).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>The schema of the reply: an answer per merchant whose line is one of the offered keys or "unsorted".</summary>
    internal static JsonElement BuildSchema(int lineCount)
    {
        JsonObject schema = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["merchants"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["merchant"] = new JsonObject { ["type"] = "integer" },
                            ["line"] = new JsonObject { ["enum"] = OptionKeys.Enum(OptionKeys.Line, lineCount, OptionKeys.Unsorted) }
                        },
                        ["required"] = new JsonArray("merchant", "line"),
                        ["additionalProperties"] = false
                    }
                }
            },
            ["required"] = new JsonArray("merchants"),
            ["additionalProperties"] = false
        };

        using JsonDocument document = JsonDocument.Parse(schema.ToJsonString());
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Turns the reply into a line per merchant, or null for one it leaves out or answers with a key that wasn't offered,
    /// and for all of them when the reply isn't the JSON asked for.
    /// </summary>
    internal static IReadOnlyList<LineId?> Parse(string reply, int merchantCount, IReadOnlyList<LineOption> lines)
    {
        LineId?[] suggested = new LineId?[merchantCount];
        foreach ((int merchant, JsonElement answer) in OptionKeys.ReadAnswers(reply, "merchants", "merchant", merchantCount))
        {
            if (OptionKeys.IndexOf(OptionKeys.Text(answer, "line"), OptionKeys.Line, lines.Count) is { } line)
            {
                suggested[merchant - 1] = lines[line].Id;
            }
        }

        return suggested;
    }
}
