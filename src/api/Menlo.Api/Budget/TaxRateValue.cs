using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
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

/// <summary>
/// Error indicating a tax rate is below 0, above 100, has more than four decimals or isn't a number.
/// </summary>
public sealed class InvalidTaxRateError()
    : BudgetError("Budget.InvalidTaxRate", "A tax rate is a percentage from 0 to 100 with up to four decimals.");

/// <summary>
/// Error indicating a tax rate was given to a line that isn't a payslip's tax line.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class TaxRateNotTaxLineError(LineId lineId)
    : BudgetError("Budget.TaxRateNotTaxLine", "Only a payslip's tax line can have a tax rate.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// The tax rate of a payslip's tax line, kept on top of the line's percentage: a tax rate is a percentage of the
/// payslip's own gross, on a line that is the payslip's tax.
/// </summary>
public static class TaxRateShim
{
    /// <summary>
    /// Reads a line's tax rate: its percentage when it follows its own payslip's gross and is that payslip's tax line.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>The rate, or <see langword="null"/> when the line has none.</returns>
    public static decimal? RateOf(Line line) =>
        line is { PayslipKind: PayslipKind.Tax, Percentage: { } percentage } && percentage.Base.PayslipId == line.PayslipId
            ? percentage.Rate
            : null;

    /// <summary>
    /// Turns the `taxRate` of an edit into a change of the line's percentage.
    /// </summary>
    /// <param name="line">The line being edited, or <see langword="null"/> when the budget has none.</param>
    /// <param name="request">The edit.</param>
    /// <returns>The change, <see langword="null"/> when the percentage stays, or why the rate is refused.</returns>
    public static Result<PercentageChange?, BudgetError> ChangeFor(Line? line, EditLineRequest request)
    {
        if (request.TaxRate is { } asked && (!asked.IsValid || (asked.Rate is { } rate && !Percentage.IsValidRate(rate))))
        {
            return new InvalidTaxRateError();
        }

        if (line is null)
        {
            return Result.Success<PercentageChange?, BudgetError>(null);
        }

        PayslipId? payslipId = request.PayslipId is { } given ? new PayslipId(given) : line.PayslipId;
        PayslipKind? kind = request.PayslipKind ?? line.PayslipKind;
        decimal? current = RateOf(line);

        // Left out, a rate stays, on the payslip the line is then in, and only while the line is still a tax line
        if (request.TaxRate is null)
        {
            if (current is null)
            {
                return Result.Success<PercentageChange?, BudgetError>(null);
            }

            if (kind != PayslipKind.Tax || payslipId is null)
            {
                return new TaxRateNotTaxLineError(line.Id);
            }

            return payslipId == line.PayslipId
                ? Result.Success<PercentageChange?, BudgetError>(null)
                : Follow(current.Value, payslipId.Value);
        }

        if (request.TaxRate.Rate is not { } set)
        {
            return Result.Success<PercentageChange?, BudgetError>(new PercentageChange(null));
        }

        return kind != PayslipKind.Tax || payslipId is null
            ? new TaxRateNotTaxLineError(line.Id)
            : Follow(set, payslipId.Value);
    }

    private static Result<PercentageChange?, BudgetError> Follow(decimal rate, PayslipId payslipId) =>
        Percentage.Create(rate, PercentageBase.OfPayslip(payslipId)).Map(p => (PercentageChange?)new PercentageChange(p));
}
