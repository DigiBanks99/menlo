namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a product group.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct ProductGroupId(Guid Value)
{
    /// <summary>
    /// Creates a new ProductGroupId with a new unique value.
    /// </summary>
    public static ProductGroupId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the identifier.
    /// </summary>
    public override string ToString() => Value.ToString();
}
