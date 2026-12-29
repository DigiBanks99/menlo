using Menlo.Lib.GlobalVariables.Enums;

namespace Menlo.Lib.GlobalVariables;

/// <summary>
/// The type of one global variable. It ties the type to its values, which are kept by kind.
/// </summary>
public interface IGlobalVariable
{
    /// <summary>Gets which variable the type holds a value of.</summary>
    static abstract GlobalVariableKind Kind { get; }
}
