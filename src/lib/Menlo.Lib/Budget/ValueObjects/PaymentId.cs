namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a payment.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct PaymentId(Guid Value)
{
    /// <summary>
    /// Creates a new PaymentId with a new unique value.
    /// </summary>
    public static PaymentId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the payment ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
