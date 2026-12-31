namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// The hours that are paid in a month. They count in the month the money comes in, not the one they were worked in.
/// </summary>
public sealed class PaidHours
{
    /// <summary>The most hours a month can have, those of 31 days.</summary>
    public const decimal Max = 744m;

    internal PaidHours(int month, decimal hours)
    {
        Month = month;
        Hours = hours;
    }

    /// <summary>
    /// Gets the month, from 1 to 12.
    /// </summary>
    public int Month { get; }

    /// <summary>
    /// Gets the hours, from 0 to <see cref="Max"/> with up to two decimals.
    /// </summary>
    public decimal Hours { get; internal set; }

    /// <summary>
    /// Whether a month can have these hours.
    /// </summary>
    public static bool IsValid(decimal hours) => hours is >= 0m and <= Max && decimal.Round(hours, 2) == hours;
}
