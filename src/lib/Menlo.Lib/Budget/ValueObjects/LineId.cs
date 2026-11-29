namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a budget line.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct LineId(Guid Value)
{
    /// <summary>
    /// Creates a new LineId with a new unique value.
    /// </summary>
    public static LineId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the line ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
