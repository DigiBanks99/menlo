namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// The part of an expense line that belongs to a rental unit, as a percentage, from a month of the budget's year
/// onwards. A month's share for a unit is the latest rental share that starts at or before it, so a share stands until
/// a later one replaces it. A share ends with a rental share of 0 from a month.
/// </summary>
public sealed class RentalShare
{
    /// <summary>The most a line can be shared with its rental units in a month, in percent.</summary>
    public const decimal MaxPercent = 100m;

    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal RentalShare(RentalUnitId rentalUnitId, int fromMonth, decimal percent)
    {
        RentalUnitId = rentalUnitId;
        FromMonth = fromMonth;
        Percent = percent;
    }

    /// <summary>
    /// Gets the rental unit the share belongs to.
    /// </summary>
    public RentalUnitId RentalUnitId { get; }

    /// <summary>
    /// Gets the month, from 1 to 12, the share starts in.
    /// </summary>
    public int FromMonth { get; }

    /// <summary>
    /// Gets the percentage of the line, from 0 to 100, that belongs to the rental unit from
    /// <see cref="FromMonth"/> onwards.
    /// </summary>
    public decimal Percent { get; internal set; }
}
