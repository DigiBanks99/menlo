namespace Menlo.Lib.Insights.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a run of Insights.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct InsightsRunId(Guid Value)
{
    /// <summary>
    /// Creates a new InsightsRunId with a new unique value.
    /// </summary>
    public static InsightsRunId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
