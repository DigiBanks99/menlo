namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a trigger.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct TriggerId(Guid Value)
{
    /// <summary>
    /// Creates a new TriggerId with a new unique value.
    /// </summary>
    public static TriggerId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the trigger ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
