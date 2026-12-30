namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a home loan.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct HomeLoanId(Guid Value)
{
    /// <summary>
    /// Creates a new HomeLoanId with a new unique value.
    /// </summary>
    public static HomeLoanId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the home loan ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
