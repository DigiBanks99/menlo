namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a change staged into a proposal.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct ProposalChangeId(Guid Value)
{
    /// <summary>
    /// Creates a new ProposalChangeId with a new unique value.
    /// </summary>
    public static ProposalChangeId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the proposal change ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
