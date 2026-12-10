using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.Api.Budget;

/// <summary>
/// A payslip tax line's tax rate as a request carries it. Left out of the JSON it is absent (<see langword="null"/>
/// where it is read), which leaves the rate as it is; <c>null</c> in the JSON clears the rate and a number sets it.
/// </summary>
/// <param name="Rate">The percentage, or <see langword="null"/> to clear the rate.</param>
/// <param name="IsValid"><see langword="false"/> when the JSON held something that isn't a number.</param>
[JsonConverter(typeof(TaxRateValueConverter))]
public sealed record TaxRateValue(decimal? Rate, bool IsValid = true);

/// <summary>
/// Reads a <see cref="TaxRateValue"/>: a number sets it, <c>null</c> clears it, anything else is marked invalid so the
/// request is refused with the domain's own error.
/// </summary>
public sealed class TaxRateValueConverter : JsonConverter<TaxRateValue>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override TaxRateValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return new TaxRateValue(null);
            case JsonTokenType.Number when reader.TryGetDecimal(out decimal rate):
                return new TaxRateValue(rate);
            default:
                reader.Skip();
                return new TaxRateValue(null, IsValid: false);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TaxRateValue value, JsonSerializerOptions options)
    {
        if (value?.Rate is { } rate)
        {
            writer.WriteNumberValue(rate);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
