namespace Menlo.Lib.Statements.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a statement.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct StatementId(Guid Value)
{
    /// <summary>
    /// Creates a new StatementId with a new unique value.
    /// </summary>
    public static StatementId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the statement ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
