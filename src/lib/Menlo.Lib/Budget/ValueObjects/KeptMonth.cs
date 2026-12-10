using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// One payer's share of a line in one month before the current month, kept as it was planned when a trigger moved or
/// an effect was added or removed. It applies to its month only and beats every change, so a frozen month never
/// changes who paid.
/// </summary>
public sealed class KeptPayer
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal KeptPayer(int month, UserId userId, int percent)
    {
        Month = month;
        UserId = userId;
        Percent = percent;
    }

    /// <summary>Gets the month, from 1 to 12.</summary>
    public int Month { get; }

    /// <summary>Gets the member who paid.</summary>
    public UserId UserId { get; }

    /// <summary>Gets the share they paid.</summary>
    public int Percent { get; }
}

/// <summary>
/// A rental unit's share of a line in one month before the current month, kept as it was planned when a trigger moved
/// or an effect was added or removed. It applies to its month only and beats every change.
/// </summary>
public sealed class KeptRentalShare
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal KeptRentalShare(RentalUnitId rentalUnitId, int month, decimal percent)
    {
        RentalUnitId = rentalUnitId;
        Month = month;
        Percent = percent;
    }

    /// <summary>Gets the rental unit.</summary>
    public RentalUnitId RentalUnitId { get; }

    /// <summary>Gets the month, from 1 to 12.</summary>
    public int Month { get; }

    /// <summary>Gets the percentage of the line the unit carried, from 0 to 100.</summary>
    public decimal Percent { get; }
}
