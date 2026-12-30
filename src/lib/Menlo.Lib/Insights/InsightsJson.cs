using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.Lib.Insights;

/// <summary>
/// A year's result, and the model's texts, as the JSON they are kept as.
/// </summary>
public static class InsightsJson
{
    // Strict, so that what an older version kept is refused when something in it is missing by now
    internal static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        IgnoreReadOnlyProperties = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(), new SubjectConverter(), new MerchantKeyConverter(), new UserIdConverter() }
    };

    /// <summary>Writes a result.</summary>
    /// <param name="result">The result.</param>
    public static string Write(YearResult result) => JsonSerializer.Serialize(result, Options);

    /// <summary>Reads a result.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The result, or <see langword="null"/> when this version can't read it.</returns>
    public static YearResult? Read(string json) => Read<YearResult>(json);

    /// <summary>Writes texts of the model.</summary>
    /// <param name="texts">The texts.</param>
    public static string WriteTexts(IReadOnlyList<WrittenText> texts) => JsonSerializer.Serialize(texts, Options);

    /// <summary>Reads texts of the model.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The texts, or <see langword="null"/> when this version can't read them.</returns>
    public static IReadOnlyList<WrittenText>? ReadTexts(string json) => Read<IReadOnlyList<WrittenText>>(json);

    private static T? Read<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // What a finding is about, with a name that says which type it is
    private sealed class SubjectConverter : JsonConverter<InsightSubject>
    {
        public override InsightSubject Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            Subject kept = JsonSerializer.Deserialize<Subject>(ref reader, options) ?? throw new JsonException("A finding is about nothing.");
            return kept switch
            {
                { Line: { } line } => line,
                { Category: { } category } => category,
                { Merchant: { } merchant } => merchant,
                { Income: { } income } => income,
                { AllCosts: { } all } => all,
                _ => throw new JsonException("A finding is about something unknown.")
            };
        }

        public override void Write(Utf8JsonWriter writer, InsightSubject value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(
                writer,
                value switch
                {
                    HistoryLine line => new Subject { Line = line },
                    HistoryCategory category => new Subject { Category = category },
                    Merchant merchant => new Subject { Merchant = merchant },
                    MemberIncome income => new Subject { Income = income },
                    AllCosts all => new Subject { AllCosts = all }
                },
                options);

        private sealed record Subject
        {
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public HistoryLine? Line { get; init; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public HistoryCategory? Category { get; init; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public Merchant? Merchant { get; init; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public MemberIncome? Income { get; init; }

            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public AllCosts? AllCosts { get; init; }
        }
    }

    private sealed class MerchantKeyConverter : JsonConverter<MerchantKey>
    {
        public override MerchantKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            MerchantKey.FromStored(reader.GetString() ?? throw new JsonException("A merchant has no key."));

        public override void Write(Utf8JsonWriter writer, MerchantKey value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value);
    }

    // A member is also the key of what each of them pays
    private sealed class UserIdConverter : JsonConverter<UserId>
    {
        public override UserId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && reader.TryGetGuid(out Guid id) ? new UserId(id) : throw new JsonException("A member has no ID.");

        public override void Write(Utf8JsonWriter writer, UserId value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value);

        public override UserId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            Guid.TryParse(reader.GetString(), out Guid id) ? new UserId(id) : throw new JsonException("A member has no ID.");

        public override void WriteAsPropertyName(Utf8JsonWriter writer, UserId value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.Value.ToString());
    }
}
