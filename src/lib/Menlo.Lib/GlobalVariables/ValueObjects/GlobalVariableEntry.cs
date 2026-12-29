using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// One value in the history of a global variable.
/// </summary>
/// <param name="Id">The value's ID.</param>
/// <param name="Value">The value.</param>
/// <param name="CountsFrom">The date it counts from.</param>
/// <param name="Version">Which state of the value this is. It moves with every change, and a change names the one it was made to.</param>
/// <param name="ChangedBy">Who changed it last, or who added it when nobody has changed it.</param>
/// <param name="ChangedAt">When that was.</param>
public sealed record GlobalVariableEntry(
    GlobalVariableValueId Id,
    GlobalVariable Value,
    DateOnly CountsFrom,
    uint Version,
    UserId? ChangedBy,
    DateTimeOffset? ChangedAt);
