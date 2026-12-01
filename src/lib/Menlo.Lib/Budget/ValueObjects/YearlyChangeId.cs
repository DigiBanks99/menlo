namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a yearly change.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct YearlyChangeId(Guid Value)
{
    /// <summary>
    /// Creates a new YearlyChangeId with a new unique value.
    /// </summary>
    public static YearlyChangeId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the yearly change ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
