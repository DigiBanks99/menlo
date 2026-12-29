namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// The rule every percentage of a global variable follows: at most two decimals, and no more than 100.
/// </summary>
internal static class PercentageRule
{
    /// <summary>The highest percentage.</summary>
    public const decimal Maximum = 100m;

    /// <summary>
    /// Whether a percentage is allowed.
    /// </summary>
    /// <param name="percent">The percentage.</param>
    /// <param name="minimum">The lowest one the variable allows.</param>
    public static bool Allows(decimal percent, decimal minimum) =>
        percent >= minimum && percent <= Maximum && decimal.Round(percent, 2) == percent;
}
