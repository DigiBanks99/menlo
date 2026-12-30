namespace Menlo.Lib.Insights;

/// <summary>
/// The numbers in the rules of <see cref="InsightFinder"/>. They are set here and nowhere else.
/// </summary>
public static class InsightRules
{
    /// <summary>The share of the income recorded in the year from which an effect is worth thinking about.</summary>
    public const decimal ThinkingShareOfIncome = 0.005m;

    /// <summary>How many comparable months a variable line needs to be above inflation.</summary>
    public const int ComparableMonths = 6;

    /// <summary>In how many of every <see cref="HigherOutOf"/> comparable months a variable line must be higher than the year before.</summary>
    public const int HigherIn = 2;

    /// <summary>See <see cref="HigherIn"/>.</summary>
    public const int HigherOutOf = 3;

    /// <summary>How many of its last months a variable line is climbing in.</summary>
    public const int ClimbingMonths = 9;

    /// <summary>
    /// How many of the pairs that those months make must go up. With 36 pairs, chance alone hardly ever gives this many.
    /// </summary>
    public const int ClimbingPairs = 28;

    /// <summary>How many months at the start and the end of a climb are compared.</summary>
    public const int ClimbingEnds = 3;

    /// <summary>In how many of the last covered months the last two changes of a climbing fixed line are.</summary>
    public const int ClimbingFixedMonths = 24;

    /// <summary>How many months a fixed line stays at its new amount before it is a jump.</summary>
    public const int JumpMonths = 3;

    /// <summary>How many months a line needs to be going well.</summary>
    public const int GoingWellMonths = 3;
}
