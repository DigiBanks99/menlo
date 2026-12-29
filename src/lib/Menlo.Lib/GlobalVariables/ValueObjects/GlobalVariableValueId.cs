namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a value of a global variable.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct GlobalVariableValueId(Guid Value)
{
    /// <summary>
    /// Creates a new GlobalVariableValueId with a new unique value.
    /// </summary>
    public static GlobalVariableValueId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the value's ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
