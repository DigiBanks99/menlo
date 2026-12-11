namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a foldedproposalchange.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct FoldedProposalChangeId(Guid Value)
{
    /// <summary>
    /// Creates a new FoldedProposalChangeId with a new unique value.
    /// </summary>
    public static FoldedProposalChangeId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
