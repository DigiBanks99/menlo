namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a product.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct ProductId(Guid Value)
{
    /// <summary>
    /// Creates a new ProductId with a new unique value.
    /// </summary>
    public static ProductId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the identifier.
    /// </summary>
    public override string ToString() => Value.ToString();
}
