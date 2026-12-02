namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a proposal.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct ProposalId(Guid Value)
{
    /// <summary>
    /// Creates a new ProposalId with a new unique value.
    /// </summary>
    public static ProposalId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the proposal ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
