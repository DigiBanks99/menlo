namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a foldedtrigger.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct FoldedTriggerId(Guid Value)
{
    /// <summary>
    /// Creates a new FoldedTriggerId with a new unique value.
    /// </summary>
    public static FoldedTriggerId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
