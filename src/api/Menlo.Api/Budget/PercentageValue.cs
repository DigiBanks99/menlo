using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.Api.Budget;

/// <summary>
/// A line's percentage as a request carries it. Left out of the JSON it is absent (<see langword="null"/> where it is
/// read), which leaves the percentage as it is; <c>null</c> in the JSON clears it and <c>{ rate, baseLineId }</c> or
/// <c>{ rate, basePayslipId }</c> sets it.
/// </summary>
/// <param name="Rate">The rate, from 0 to 100 with up to four decimals, or <see langword="null"/> when it wasn't given.</param>
/// <param name="BaseLineId">The line to follow.</param>
/// <param name="BasePayslipId">The payslip whose gross pay to follow.</param>
/// <param name="Clears">Whether the JSON was <c>null</c>, so the percentage is cleared.</param>
/// <param name="IsValid"><see langword="false"/> when the JSON held something that isn't a percentage.</param>
[JsonConverter(typeof(PercentageValueConverter))]
public sealed record PercentageValue(
    decimal? Rate,
    Guid? BaseLineId = null,
    Guid? BasePayslipId = null,
    bool Clears = false,
    bool IsValid = true)
{
    /// <summary>
    /// Turns the percentage of an edit into a change of the line's percentage.
    /// </summary>
    /// <param name="value">The request's percentage, or <see langword="null"/> when it was left out.</param>
    /// <returns>The change, <see langword="null"/> when the percentage stays, or why it is refused.</returns>
    public static Result<PercentageChange?, BudgetError> ChangeFor(PercentageValue? value)
    {
        if (value is null)
        {
            return Result.Success<PercentageChange?, BudgetError>(null);
        }

        if (value.Clears)
        {
            return Result.Success<PercentageChange?, BudgetError>(new PercentageChange(null));
        }

        if (!value.IsValid || value.Rate is not { } rate || (value.BaseLineId is null) == (value.BasePayslipId is null))
        {
            return new InvalidPercentageError();
        }

        PercentageBase @base = value.BaseLineId is { } line
            ? PercentageBase.OfLine(new LineId(line))
            : PercentageBase.OfPayslip(new PayslipId(value.BasePayslipId!.Value));

        return Percentage.Create(rate, @base).Map(p => (PercentageChange?)new PercentageChange(p));
    }
}

/// <summary>
/// Reads a <see cref="PercentageValue"/>: an object sets it, <c>null</c> clears it, anything else is marked invalid so
/// the request is refused with the domain's own error.
/// </summary>
public sealed class PercentageValueConverter : JsonConverter<PercentageValue>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override PercentageValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return new PercentageValue(null, Clears: true);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return Invalid;
        }

        decimal? rate = null;
        Guid? baseLineId = null;
        Guid? basePayslipId = null;
        bool valid = true;
        while (true)
        {
            if (!reader.Read())
            {
                throw new JsonException("The percentage object isn't finished.");
            }

            if (reader.TokenType == JsonTokenType.EndObject)
            {
                break;
            }

            string name = reader.GetString() ?? string.Empty;
            reader.Read();
            if (name.Equals("rate", StringComparison.OrdinalIgnoreCase))
            {
                if (reader.TokenType == JsonTokenType.Number && reader.TryGetDecimal(out decimal number))
                {
                    rate = number;
                }
                else
                {
                    valid = false;
                    reader.Skip();
                }
            }
            else if (name.Equals("baseLineId", StringComparison.OrdinalIgnoreCase))
            {
                valid &= ReadId(ref reader, out baseLineId);
            }
            else if (name.Equals("basePayslipId", StringComparison.OrdinalIgnoreCase))
            {
                valid &= ReadId(ref reader, out basePayslipId);
            }
            else
            {
                reader.Skip();
            }
        }

        return new PercentageValue(rate, baseLineId, basePayslipId, IsValid: valid);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, PercentageValue value, JsonSerializerOptions options)
    {
        if (value is null || value.Clears || !value.IsValid)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartObject();
        if (value.Rate is { } rate)
        {
            writer.WriteNumber("rate", rate);
        }

        if (value.BaseLineId is { } line)
        {
            writer.WriteString("baseLineId", line);
        }

        if (value.BasePayslipId is { } payslip)
        {
            writer.WriteString("basePayslipId", payslip);
        }

        writer.WriteEndObject();
    }

    private static PercentageValue Invalid => new(null, IsValid: false);

    // An id left null is absent; one that isn't a GUID makes the percentage invalid
    private static bool ReadId(ref Utf8JsonReader reader, out Guid? id)
    {
        id = null;
        if (reader.TokenType == JsonTokenType.Null)
        {
            return true;
        }

        if (reader.TokenType == JsonTokenType.String && reader.TryGetGuid(out Guid parsed))
        {
            id = parsed;
            return true;
        }

        reader.Skip();
        return false;
    }
}
