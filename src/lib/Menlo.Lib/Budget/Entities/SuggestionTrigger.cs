using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What the agent noticed about a line that made it suggest a change. A line has at most one open suggestion for each.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SuggestionTrigger
{
    /// <summary>A variable line is running over its trend.</summary>
    VariableOverTrend = 1,

    /// <summary>A variable line is running under its trend.</summary>
    VariableUnderTrend = 2,

    /// <summary>A provision is going over.</summary>
    ProvisionOver = 3,

    /// <summary>A fixed line has been paid at a new amount in two recorded months running.</summary>
    FixedAmountChanged = 4,

    /// <summary>An event line's month has passed with nothing recorded.</summary>
    EventMissed = 5
}
