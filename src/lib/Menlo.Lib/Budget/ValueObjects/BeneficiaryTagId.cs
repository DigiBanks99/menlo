namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a beneficiary tag.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct BeneficiaryTagId(Guid Value)
{
    /// <summary>
    /// Creates a new BeneficiaryTagId with a new unique value.
    /// </summary>
    public static BeneficiaryTagId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the beneficiary tag ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
