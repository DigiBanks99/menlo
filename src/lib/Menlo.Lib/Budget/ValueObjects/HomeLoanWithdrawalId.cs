namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a withdrawal from a home loan.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct HomeLoanWithdrawalId(Guid Value)
{
    /// <summary>
    /// Creates a new HomeLoanWithdrawalId with a new unique value.
    /// </summary>
    public static HomeLoanWithdrawalId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the withdrawal ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
