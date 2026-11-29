using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Menlo.AI.Services;

/// <summary>
/// Maps a receipt's items onto budget lines with the chat model. The prompt and the schema are here, together, so they
/// are easy to tune. The model sees short keys (L1, C1), not ids: they keep the prompt small on CPU, and the schema
/// limits every answer to a key it was offered. Nothing is logged: slips are private.
/// </summary>
internal sealed class ReceiptItemMapper(IChatClient chat, IOptions<AiSettings> settings, IModelGate gate) : IReceiptItemMapper
{
    internal const string SchemaName = "receipt_mapping";
    internal const string Unsorted = "unsorted";
    internal const string NoCategory = "none";

    internal const string Prompt =
        "Sort the items of a till slip onto the lines of a household budget. Reply with JSON only.\n" +
        "For each item, in order, give its number as item, and:\n" +
        "- line: the key of the budget line the money was for (what it was for, not what was bought: fuel for a " +
        "generator goes under electricity), or \"unsorted\" if no line clearly fits. Never guess.\n" +
        "- category: when line is \"unsorted\", the key of the category it belongs in, or \"none\" if you cannot tell; " +
        "otherwise \"none\".";

    private readonly bool _enableThinking = settings.Value.EnableThinking;
    private readonly TimeSpan _timeout = settings.Value.MappingTimeout;

    public async Task<IReadOnlyList<ItemPlacement>> MapAsync(
        string? merchant,
        IReadOnlyList<ReceiptLine> items,
        IReadOnlyList<LineOption> lines,
        IReadOnlyList<CategoryOption> categories,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(categories);

        ItemPlacement[] placements = new ItemPlacement[items.Count];
        if (items.Count == 0 || (lines.Count == 0 && categories.Count == 0))
        {
            // Nothing to choose from: no need to ask
            return placements;
        }

        ChatOptions options = LlamaChatOptions.Create(_enableThinking);
        options.ResponseFormat = ChatResponseFormat.ForJsonSchema(
            BuildSchema(lines.Count, categories.Count), SchemaName, "Where each item of a payment slip goes in the budget.");

        // The timeout starts once the call is through the gate: waiting behind another call must not count against it
        using IDisposable lease = await gate.EnterAsync(cancellationToken);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        try
        {
            ChatResponse response = await chat.GetResponseAsync(
                [new ChatMessage(ChatRole.User, BuildPrompt(merchant, items, lines, categories))], options, timeout.Token);
            return Parse(response.Text, items.Count, lines, categories);
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The chat model did not answer within {_timeout}.", ex);
        }
    }

    internal static string BuildPrompt(
        string? merchant, IReadOnlyList<ReceiptLine> items, IReadOnlyList<LineOption> lines, IReadOnlyList<CategoryOption> categories)
    {
        StringBuilder text = new(Prompt);
        text.Append("\n\nBudget lines:\n");
        for (int index = 0; index < lines.Count; index++)
        {
            text.Append("L").Append(index + 1).Append(": ").Append(lines[index].Path).Append('\n');
        }

        text.Append("\nCategories:\n");
        for (int index = 0; index < categories.Count; index++)
        {
            text.Append("C").Append(index + 1).Append(": ").Append(categories[index].Path).Append('\n');
        }

        text.Append("\nSlip");
        if (!string.IsNullOrWhiteSpace(merchant))
        {
            text.Append(" from ").Append(merchant.Trim());
        }

        text.Append(":\n");
        for (int index = 0; index < items.Count; index++)
        {
            text.Append(index + 1).Append(": ").Append(string.IsNullOrWhiteSpace(items[index].Description) ? "(no description)" : items[index].Description!.Trim()).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// The schema of the reply: an answer per item whose line is one of the offered keys or "unsorted", and whose
    /// category is one of the offered keys or "none".
    /// </summary>
    internal static JsonElement BuildSchema(int lineCount, int categoryCount)
    {
        JsonArray lineKeys = [.. Enumerable.Range(1, lineCount).Select(n => (JsonNode)$"L{n}"), Unsorted];
        JsonArray categoryKeys = [.. Enumerable.Range(1, categoryCount).Select(n => (JsonNode)$"C{n}"), NoCategory];

        JsonObject schema = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["items"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["item"] = new JsonObject { ["type"] = "integer" },
                            ["line"] = new JsonObject { ["enum"] = lineKeys },
                            ["category"] = new JsonObject { ["enum"] = categoryKeys }
                        },
                        ["required"] = new JsonArray("item", "line", "category"),
                        ["additionalProperties"] = false
                    }
                }
            },
            ["required"] = new JsonArray("items"),
            ["additionalProperties"] = false
        };

        using JsonDocument document = JsonDocument.Parse(schema.ToJsonString());
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Turns the reply into a placement per item. An item the reply leaves out, repeats, numbers wrongly or answers
    /// with a key that wasn't offered is unsorted; so is everything when the reply isn't the JSON asked for.
    /// </summary>
    internal static IReadOnlyList<ItemPlacement> Parse(
        string reply, int itemCount, IReadOnlyList<LineOption> lines, IReadOnlyList<CategoryOption> categories)
    {
        ItemPlacement[] placements = new ItemPlacement[itemCount];
        if (string.IsNullOrWhiteSpace(reply))
        {
            return placements;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(reply, new JsonDocumentOptions { AllowTrailingCommas = true });
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("items", out JsonElement answers)
                || answers.ValueKind != JsonValueKind.Array)
            {
                return placements;
            }

            HashSet<int> answered = [];
            foreach (JsonElement answer in answers.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object))
            {
                if (!answer.TryGetProperty("item", out JsonElement number)
                    || number.ValueKind != JsonValueKind.Number
                    || !number.TryGetInt32(out int itemNumber)
                    || itemNumber < 1 || itemNumber > itemCount
                    || !answered.Add(itemNumber))
                {
                    continue;
                }

                string? line = Text(answer, "line");
                string? category = Text(answer, "category");
                if (Index(line, 'L', lines.Count) is { } lineIndex)
                {
                    placements[itemNumber - 1] = new ItemPlacement(lines[lineIndex].Id, null);
                }
                else if (Index(category, 'C', categories.Count) is { } categoryIndex)
                {
                    placements[itemNumber - 1] = new ItemPlacement(null, categories[categoryIndex].Id);
                }
            }
        }
        catch (JsonException)
        {
            return new ItemPlacement[itemCount];
        }

        return placements;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;

    // "L3" with 5 lines offered is index 2; anything else, including "unsorted", isn't an index
    private static int? Index(string? key, char prefix, int count) =>
        key is { Length: > 1 }
        && char.ToUpperInvariant(key[0]) == prefix
        && int.TryParse(key.AsSpan(1), out int number)
        && number >= 1 && number <= count
            ? number - 1
            : null;
}
