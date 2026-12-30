namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// A change to a global variable that was saved.
/// </summary>
/// <param name="Id">The ID of the value that was added, corrected or removed.</param>
/// <param name="Messages">What else changed because of it, one sentence for the person each.</param>
public sealed record GlobalVariableSaved(GlobalVariableValueId Id, IReadOnlyList<string> Messages);
