namespace Menlo.Lib.Insights;

/// <summary>
/// The numbers in the rules of <see cref="InsightFinder"/>. They are set here and nowhere else.
/// </summary>
public static class InsightRules
{
    /// <summary>
    /// The version of the rules and their sentences. Raise it with any change to what is found or how it is told, so that
    /// every year is worked out again.
    /// </summary>
    public const int Version = 1;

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

    /// <summary>How far above the rest of the year a month is high, as a factor.</summary>
    public const decimal HighMonth = 1.2m;

    /// <summary>How many of the last covered months are looked at for a merchant without a line.</summary>
    public const int MerchantMonths = 4;

    /// <summary>In how many of them it was paid.</summary>
    public const int MerchantPaidIn = 3;

    /// <summary>How many comparable months it takes to say that costs outgrow income.</summary>
    public const int OutgrowingMonths = 6;

    /// <summary>How many of the last covered months are looked at for a cost that hurts.</summary>
    public const int HurtingMonths = 12;

    /// <summary>In how many of them it went over its plan.</summary>
    public const int HurtingIn = 3;

    /// <summary>In how many months a line is planned at most, when its plan and the habit differ.</summary>
    public const int PlannedInAtMost = 3;

    /// <summary>How many covered months it takes to see a habit.</summary>
    public const int HabitMonths = 6;

    /// <summary>In how many of every <see cref="HabitOutOf"/> covered months a habit is paid.</summary>
    public const int HabitIn = 2;

    /// <summary>See <see cref="HabitIn"/>.</summary>
    public const int HabitOutOf = 3;

    /// <summary>How many covered months in a row an income is below its plan.</summary>
    public const int IncomeMonths = 3;

    /// <summary>How much larger the effect of a story that was put away may get before it shows again, as a factor.</summary>
    public const decimal PutAwayGrowth = 1.2m;
}
