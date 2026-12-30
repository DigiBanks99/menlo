namespace Menlo.Lib.Insights.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for an insight that was put away.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct PutAwayInsightId(Guid Value)
{
    /// <summary>
    /// Creates a new PutAwayInsightId with a new unique value.
    /// </summary>
    public static PutAwayInsightId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
