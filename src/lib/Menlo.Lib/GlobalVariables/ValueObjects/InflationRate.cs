using CSharpFunctionalExtensions;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using System.Text.Json.Serialization;

namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// The percentage prices went up by in a year, such as 4.5. It is below 0 when prices went down.
/// </summary>
public sealed record InflationRate : IGlobalVariable
{
    [JsonConstructor]
    private InflationRate(decimal percent) => Percent = percent;

    /// <inheritdoc />
    public static GlobalVariableKind Kind => GlobalVariableKind.InflationRate;

    /// <summary>Gets the percentage: 4.5 is 4.5%.</summary>
    public decimal Percent { get; }

    /// <summary>
    /// Makes an inflation rate.
    /// </summary>
    /// <param name="percent">The percentage, from -100 to 100 with at most two decimals.</param>
    /// <returns>The rate, or why the percentage isn't allowed.</returns>
    public static Result<InflationRate, GlobalVariableError> Create(decimal percent) =>
        PercentageRule.Allows(percent, minimum: -100m)
            ? new InflationRate(percent)
            : new InvalidPercentageError(percent, minimum: -100m);
}
