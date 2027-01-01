using Menlo.AI.Interfaces;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Text.Json;

namespace Menlo.AI.Services;

/// <summary>
/// Reads a receipt's photos with <see cref="IVisionService"/>, asking for JSON in <see cref="Schema"/>. The prompt and
/// the schema are here, together, so they are easy to tune. Nothing is logged: photos and slips are private.
/// </summary>
internal sealed class ReceiptReader(
    ILogger<ReceiptReader> logger,
    IVisionService vision) : IReceiptReader
{
    internal const string Currency = "ZAR";
    internal const string SchemaName = "receipt_reading";

    internal const string Prompt =
    $"""
        These images are the pages of one till slip or payment slip, in order.
        Your goal is to extract the items, their quanitities and the item prices and charges and the total from the slip and output the result in structured JSON.
        You can ignore Net totals, VAT, contact details, addresses, registration numbers and notices.
        Focus on the Gross total that was paid.
        Extract the line items verbatim.
        Attempt to extract a date if available and the store name if available.
        Read it and reply with JSON only.

        Schema:
        {Schema}
    """;

    /// <summary>
    /// The JSON schema of the reply. Every field is required but may be null, so the model always answers every
    /// question, and says null instead of guessing.
    /// </summary>
    internal const string Schema = """
        {
          "type": "object",
          "properties": {
            "total": { "type": ["number", "null"] },
            "date": { "type": ["string", "null"] },
            "merchant": { "type": ["string", "null"] },
            "isRefund": { "type": ["boolean", "null"] },
            "lines": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "description": { "type": ["string", "null"] },
                  "amount": { "type": ["number", "null"] },
                  "discount": { "type": ["number", "null"] }
                },
                "required": ["description", "amount", "discount"],
                "additionalProperties": false
              }
            },
            "discounts": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "text": { "type": ["string", "null"] },
                  "amount": { "type": ["number", "null"] }
                },
                "required": ["text", "amount"],
                "additionalProperties": false
              }
            },
            "unreadLines": { "type": ["integer", "null"] },
            "sawMoreThanOneTotal": { "type": ["boolean", "null"] }
          },
          "required": ["total", "date", "merchant", "isRefund", "lines", "discounts", "unreadLines", "sawMoreThanOneTotal"],
          "additionalProperties": false
        }
        """;

    internal static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(
        JsonDocument.Parse(Schema).RootElement.Clone(), SchemaName, "What was read from a payment slip.");

    public async Task<ReceiptReading> ReadAsync(
        IReadOnlyList<byte[]> photos,
        Func<CancellationToken, Task>? started = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photos);
        if (photos.Count == 0)
        {
            throw new ArgumentException("There are no photos to read.", nameof(photos));
        }

        string reply = await vision.AnalyzeImagesAsync(photos, "image/jpeg", Prompt, Format, started, cancellationToken);
        logger.ReceiptRead(photos.Count, reply.Length, reply);
        return Parse(reply);
    }

    /// <summary>
    /// Turns the model's reply into a reading. Anything that isn't the JSON asked for reads as empty, and a field of
    /// the wrong type is left empty rather than failing the rest.
    /// </summary>
    internal static ReceiptReading Parse(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return ReceiptReading.Empty;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(reply, new JsonDocumentOptions { AllowTrailingCommas = true });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return ReceiptReading.Empty;
            }

            List<ReceiptLine> lines = [];
            foreach (JsonElement item in Objects(root, "lines"))
            {
                ReceiptLine line = new(Text(item, "description"), Amount(item, "amount"), Discount(item, "discount"));
                if (line.Description is not null || line.Amount is not null)
                {
                    lines.Add(line);
                }
            }

            List<ReceiptDiscount> discounts = [];
            foreach (JsonElement item in Objects(root, "discounts"))
            {
                if (Discount(item, "amount") is { } amount)
                {
                    discounts.Add(new ReceiptDiscount(Text(item, "text"), amount));
                }
            }

            return new ReceiptReading(
                Amount(root, "total"),
                Date(root, "date"),
                Text(root, "merchant"),
                Flag(root, "isRefund"),
                lines,
                Count(root, "unreadLines"),
                Flag(root, "sawMoreThanOneTotal"))
            {
                Discounts = discounts
            }.WithoutDiscountsAlreadyInThePrices();
        }
        catch (JsonException)
        {
            return ReceiptReading.Empty;
        }
    }

    private static IEnumerable<JsonElement> Objects(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)
            : [];

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static Money? Amount(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDecimal(out decimal amount)
            ? Money.Create(amount, Currency).Value
            : null;

    // A slip prints a discount below zero, and the model may copy that
    private static Money? Discount(JsonElement element, string name) =>
        Amount(element, name) is { Amount: not 0m } discount ? discount with { Amount = Math.Abs(discount.Amount) } : null;

    private static DateOnly? Date(JsonElement element, string name) =>
        Text(element, name) is { } text
        && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? date
            : null;

    private static bool? Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static int? Count(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out int count) && count >= 0
            ? count
            : null;
}
