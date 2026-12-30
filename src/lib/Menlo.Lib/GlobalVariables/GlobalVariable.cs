using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.GlobalVariables;

/// <summary>
/// A value of any one global variable. A <c>switch</c> over it names every type and has no <c>_</c> arm, so the compiler
/// shows each place that a new variable needs.
/// </summary>
public union GlobalVariable(InterestRate, InflationRate, SalaryIncrease)
{
    /// <summary>Gets which variable this is a value of.</summary>
    public GlobalVariableKind Kind => this switch
    {
        InterestRate => KindOf<InterestRate>(),
        InflationRate => KindOf<InflationRate>(),
        SalaryIncrease => KindOf<SalaryIncrease>()
    };

    private static GlobalVariableKind KindOf<T>() where T : IGlobalVariable => T.Kind;
}
