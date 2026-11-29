namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a split of a payment.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct PaymentSplitId(Guid Value)
{
    /// <summary>
    /// Creates a new PaymentSplitId with a new unique value.
    /// </summary>
    public static PaymentSplitId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the split ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
