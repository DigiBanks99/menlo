using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.GlobalVariables.Errors;

/// <summary>
/// Base class for global variable domain errors.
/// </summary>
/// <param name="code">Machine-readable error code.</param>
/// <param name="message">Human-readable error message.</param>
public class GlobalVariableError(string code, string message) : Error(code, message);

/// <summary>
/// Error indicating a percentage is outside what the variable allows, or has more than two decimals.
/// </summary>
/// <param name="percent">The percentage given.</param>
/// <param name="minimum">The lowest percentage the variable allows.</param>
public sealed class InvalidPercentageError(decimal percent, decimal minimum)
    : GlobalVariableError(
        "GlobalVariable.InvalidPercentage",
        string.Create(CultureInfo.InvariantCulture, $"Enter a percentage from {minimum:0} to 100, with at most two decimals."))
{
    /// <summary>Gets the percentage given.</summary>
    public decimal Percent { get; } = percent;

    /// <summary>Gets the lowest percentage the variable allows.</summary>
    public decimal Minimum { get; } = minimum;
}

/// <summary>
/// Error indicating the variable already has a value that counts from the date.
/// </summary>
/// <param name="kind">The variable.</param>
/// <param name="countsFrom">The date.</param>
public sealed class DateTakenError(GlobalVariableKind kind, DateOnly countsFrom)
    : GlobalVariableError(
        "GlobalVariable.DateTaken",
        string.Create(CultureInfo.InvariantCulture, $"There is already a value from {countsFrom:d MMMM yyyy}. Choose another date."))
{
    /// <summary>Gets the variable.</summary>
    public GlobalVariableKind Kind { get; } = kind;

    /// <summary>Gets the date.</summary>
    public DateOnly CountsFrom { get; } = countsFrom;
}

/// <summary>
/// Error indicating someone else changed the value after it was read.
/// </summary>
public sealed class ValueChangedError()
    : GlobalVariableError("GlobalVariable.ValueChanged", "Someone else changed this value. Nothing of yours was saved.");

/// <summary>
/// Error indicating the value doesn't exist, or doesn't any more.
/// </summary>
/// <param name="id">The value's ID.</param>
public sealed class ValueNotFoundError(GlobalVariableValueId id)
    : GlobalVariableError("GlobalVariable.ValueNotFound", "This value doesn't exist any more.")
{
    /// <summary>Gets the value's ID.</summary>
    public GlobalVariableValueId Id { get; } = id;
}
