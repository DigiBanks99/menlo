namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a seasonal variation.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct SeasonalVariationId(Guid Value)
{
    /// <summary>
    /// Creates a new SeasonalVariationId with a new unique value.
    /// </summary>
    public static SeasonalVariationId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the seasonal variation ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
