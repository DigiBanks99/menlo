using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// One payer's share in a triggered who-pays change. A change keeps one row per payer; the rows that share an
/// <see cref="ChangeId"/> are its whole split, which starts in its trigger's month.
/// </summary>
public sealed class TriggeredPayer
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal TriggeredPayer(TriggeredPayerChangeId changeId, TriggerId triggerId, UserId userId, int percent, int sequence)
    {
        ChangeId = changeId;
        TriggerId = triggerId;
        UserId = userId;
        Percent = percent;
        Sequence = sequence;
    }

    /// <summary>
    /// Gets the ID of the change this row belongs to.
    /// </summary>
    public TriggeredPayerChangeId ChangeId { get; }

    /// <summary>
    /// Gets the trigger whose month the split starts in.
    /// </summary>
    public TriggerId TriggerId { get; }

    /// <summary>
    /// Gets the member who pays.
    /// </summary>
    public UserId UserId { get; }

    /// <summary>
    /// Gets the share they pay, a whole percentage from 1 to 100.
    /// </summary>
    public int Percent { get; }

    /// <summary>
    /// Gets the order the change was added in on its line. Of two changes that start in the same month, the later one
    /// wins.
    /// </summary>
    public int Sequence { get; }
}

/// <summary>
/// A triggered who-pays change: a whole split that starts in a trigger's month and moves with the trigger.
/// </summary>
/// <param name="Id">The change's ID.</param>
/// <param name="TriggerId">The trigger whose month the split starts in.</param>
/// <param name="Payers">The split.</param>
/// <param name="Sequence">The order it was added in on its line.</param>
public sealed record TriggeredPayerChange(
    TriggeredPayerChangeId Id,
    TriggerId TriggerId,
    IReadOnlyList<Payer> Payers,
    int Sequence);
