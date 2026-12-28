using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Menlo.AI.Services;

/// <summary>
/// The short keys (L1, C1) the mapping prompts offer the model in place of ids. They keep a prompt small on CPU, and a
/// reply's schema can limit every answer to a key that was offered.
/// </summary>
internal static class OptionKeys
{
    public const char Line = 'L';
    public const char Category = 'C';

    /// <summary>The answer for something no line clearly fits.</summary>
    public const string Unsorted = "unsorted";

    /// <summary>Lists options in a prompt, one to a line: "L1: Home / Water".</summary>
    public static StringBuilder AppendOptions(this StringBuilder text, char prefix, IEnumerable<string> paths)
    {
        foreach ((int index, string path) in paths.Index())
        {
            text.Append(prefix).Append(index + 1).Append(": ").Append(path).Append('\n');
        }

        return text;
    }

    /// <summary>The keys offered, with the answer for none of them, for the schema of a reply.</summary>
    public static JsonArray Enum(char prefix, int count, string none) =>
        [.. Enumerable.Range(1, count).Select(n => (JsonNode)$"{prefix}{n}"), none];

    /// <summary>"L3" with 5 lines offered is index 2. Anything else, "unsorted" included, is null.</summary>
    public static int? IndexOf(string? key, char prefix, int count) =>
        key is { Length: > 1 }
        && char.ToUpperInvariant(key[0]) == prefix
        && int.TryParse(key.AsSpan(1), out int number)
        && number >= 1 && number <= count
            ? number - 1
            : null;

    /// <summary>
    /// The answers in a reply, by the number they are for: an array of objects under <paramref name="list"/>, each with its
    /// number under <paramref name="number"/>. Numbers that weren't asked about, or come a second time, are left out, and
    /// a reply that isn't the JSON asked for has none.
    /// </summary>
    public static IReadOnlyDictionary<int, JsonElement> ReadAnswers(string reply, string list, string number, int count)
    {
        Dictionary<int, JsonElement> answers = [];
        if (string.IsNullOrWhiteSpace(reply))
        {
            return answers;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(reply, new JsonDocumentOptions { AllowTrailingCommas = true });
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(list, out JsonElement found)
                || found.ValueKind != JsonValueKind.Array)
            {
                return answers;
            }

            foreach (JsonElement answer in found.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object))
            {
                if (answer.TryGetProperty(number, out JsonElement value)
                    && value.ValueKind == JsonValueKind.Number
                    && value.TryGetInt32(out int asked)
                    && asked >= 1 && asked <= count)
                {
                    answers.TryAdd(asked, answer.Clone());
                }
            }

            return answers;
        }
        catch (JsonException)
        {
            return answers;
        }
    }

    /// <summary>A text answer, or null when it is missing or isn't text.</summary>
    public static string? Text(JsonElement answer, string name) =>
        answer.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;
}
