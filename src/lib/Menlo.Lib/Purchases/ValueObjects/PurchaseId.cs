namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a purchase.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct PurchaseId(Guid Value)
{
    /// <summary>
    /// Creates a new PurchaseId with a new unique value.
    /// </summary>
    public static PurchaseId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the purchase ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
