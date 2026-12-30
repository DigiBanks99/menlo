namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a spelling.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct SpellingId(Guid Value)
{
    /// <summary>
    /// Creates a new SpellingId with a new unique value.
    /// </summary>
    public static SpellingId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the identifier.
    /// </summary>
    public override string ToString() => Value.ToString();
}
