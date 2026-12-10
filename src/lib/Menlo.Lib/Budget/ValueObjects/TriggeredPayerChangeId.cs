namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a triggered who-pays change.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct TriggeredPayerChangeId(Guid Value)
{
    /// <summary>
    /// Creates a new TriggeredPayerChangeId with a new unique value.
    /// </summary>
    public static TriggeredPayerChangeId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
