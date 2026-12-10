namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a triggered rental share.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct TriggeredRentalShareId(Guid Value)
{
    /// <summary>
    /// Creates a new TriggeredRentalShareId with a new unique value.
    /// </summary>
    public static TriggeredRentalShareId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
