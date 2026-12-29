namespace Menlo.Lib.GlobalVariables.Enums;

/// <summary>
/// The global variables there are. The set is closed: each one has its own type in <see cref="GlobalVariable"/>.
/// </summary>
public enum GlobalVariableKind
{
    /// <summary>The percentage the bank charges on the home loan.</summary>
    InterestRate,

    /// <summary>The percentage prices went up by in a year.</summary>
    InflationRate
}
