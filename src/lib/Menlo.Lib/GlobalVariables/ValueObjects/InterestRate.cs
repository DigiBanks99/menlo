using CSharpFunctionalExtensions;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using System.Text.Json.Serialization;

namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// The percentage the bank charges on the home loan, such as 10.25. It is never below 0.
/// </summary>
public sealed record InterestRate : IGlobalVariable
{
    [JsonConstructor]
    private InterestRate(decimal percent) => Percent = percent;

    /// <inheritdoc />
    public static GlobalVariableKind Kind => GlobalVariableKind.InterestRate;

    /// <summary>Gets the percentage: 10.25 is 10.25%.</summary>
    public decimal Percent { get; }

    /// <summary>
    /// Makes an interest rate.
    /// </summary>
    /// <param name="percent">The percentage, from 0 to 100 with at most two decimals.</param>
    /// <returns>The rate, or why the percentage isn't allowed.</returns>
    public static Result<InterestRate, GlobalVariableError> Create(decimal percent) =>
        PercentageRule.Allows(percent, minimum: 0m)
            ? new InterestRate(percent)
            : new InvalidPercentageError(percent, minimum: 0m);
}
