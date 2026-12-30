using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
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
/// Error indicating someone else changed a budget that the value changes, at the same time.
/// </summary>
public sealed class PlanChangedError()
    : GlobalVariableError("GlobalVariable.PlanChanged", "Someone else changed the budget at the same time. Nothing was saved. Try again.");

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

/// <summary>
/// Error indicating a month isn't one of the twelve.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class InvalidMonthError(int month)
    : GlobalVariableError("GlobalVariable.InvalidMonth", "Choose a month.")
{
    /// <summary>Gets the month given.</summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating an increase of 0%, which is none.
/// </summary>
public sealed class ZeroIncreaseError()
    : GlobalVariableError("GlobalVariable.ZeroIncrease", "0% is no increase. Enter another percentage, or remove the month.");

/// <summary>
/// Error indicating a member has two increases in the same month.
/// </summary>
/// <param name="member">The member.</param>
/// <param name="month">The month, from 1 to 12.</param>
public sealed class MonthTwiceError(UserId member, int month)
    : GlobalVariableError(
        "GlobalVariable.MonthTwice",
        $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month)} is here twice. Choose another month.")
{
    /// <summary>Gets the member.</summary>
    public UserId Member { get; } = member;

    /// <summary>Gets the month, from 1 to 12.</summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a salary increase without a single increase in it.
/// </summary>
public sealed class NoIncreasesError()
    : GlobalVariableError("GlobalVariable.NoIncreases", "Give at least one member an increase.");

/// <summary>
/// Error indicating a value names someone who isn't a member.
/// </summary>
/// <param name="member">The ID given.</param>
public sealed class UnknownMemberError(UserId member)
    : GlobalVariableError("GlobalVariable.UnknownMember", "One of the increases is for someone who isn't a member. Nothing was saved.")
{
    /// <summary>Gets the ID given.</summary>
    public UserId Member { get; } = member;
}
