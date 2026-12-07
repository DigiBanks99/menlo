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
    EventMissed = 5,

    /// <summary>A net goes below zero, and a follow of a line answers it.</summary>
    NetFollow = 6,

    /// <summary>A net goes below zero, and a cut to a line answers it.</summary>
    NetCut = 7,

    /// <summary>A net goes below zero, and pausing a line for some months answers it.</summary>
    NetPause = 8,

    /// <summary>A net goes below zero, and a change of who pays a line answers it.</summary>
    NetWhoPays = 9,

    /// <summary>A net goes below zero, and moving money between members answers it.</summary>
    NetMoveMoney = 10
}
