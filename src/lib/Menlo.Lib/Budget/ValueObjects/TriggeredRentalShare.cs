namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A rental unit's share of an expense line that starts in a trigger's month and moves with the trigger. A share of 0
/// ends the unit's share.
/// </summary>
public sealed class TriggeredRentalShare
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal TriggeredRentalShare(TriggeredRentalShareId id, TriggerId triggerId, RentalUnitId rentalUnitId, decimal percent, int sequence)
    {
        Id = id;
        TriggerId = triggerId;
        RentalUnitId = rentalUnitId;
        Percent = percent;
        Sequence = sequence;
    }

    /// <summary>
    /// Gets the unique identifier for this triggered rental share.
    /// </summary>
    public TriggeredRentalShareId Id { get; }

    /// <summary>
    /// Gets the trigger whose month the share starts in.
    /// </summary>
    public TriggerId TriggerId { get; }

    /// <summary>
    /// Gets the rental unit the share belongs to.
    /// </summary>
    public RentalUnitId RentalUnitId { get; }

    /// <summary>
    /// Gets the percentage of the line, from 0 to 100, that belongs to the rental unit.
    /// </summary>
    public decimal Percent { get; }

    /// <summary>
    /// Gets the order the share was added in on its line. Of two shares for a unit that start in the same month, the
    /// later one wins.
    /// </summary>
    public int Sequence { get; }
}
