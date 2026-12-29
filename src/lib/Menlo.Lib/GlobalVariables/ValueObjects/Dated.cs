namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// The value of a global variable that counts on a date, and since when.
/// </summary>
/// <typeparam name="T">The variable's type.</typeparam>
/// <param name="Value">The value.</param>
/// <param name="CountsFrom">The date the value counts from.</param>
public sealed record Dated<T>(T Value, DateOnly CountsFrom);
