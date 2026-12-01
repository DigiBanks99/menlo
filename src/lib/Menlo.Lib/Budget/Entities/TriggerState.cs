using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Whether the thing a trigger stands for has happened.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TriggerState
{
    /// <summary>The thing is still expected to happen, in the trigger's expected month.</summary>
    Expected = 1,

    /// <summary>The thing has happened.</summary>
    Realized = 2
}
