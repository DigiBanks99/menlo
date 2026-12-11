using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What one folded trigger did on one line of next year's budget: its conditional changes, its triggered who-pays
/// changes and its triggered rental shares, as the line held them in the year they came from. A line is part of its
/// budget, and so is this: only year copy writes it.
/// </summary>
public sealed class FoldedLineEffect
{
    private readonly List<FoldedConditionalChange> _conditionalChanges = [];
    private readonly List<FoldedPayer> _payers = [];
    private readonly List<FoldedRentalShare> _rentalShares = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    internal FoldedLineEffect(FoldedTriggerId foldedTriggerId) => FoldedTriggerId = foldedTriggerId;

    /// <summary>
    /// Gets the folded trigger the effect belongs to.
    /// </summary>
    public FoldedTriggerId FoldedTriggerId { get; }

    /// <summary>
    /// Gets the trigger's conditional changes on the line, in the order the line held them.
    /// </summary>
    public IReadOnlyList<FoldedConditionalChange> ConditionalChanges => [.. _conditionalChanges.OrderBy(c => c.Position)];

    /// <summary>
    /// Gets the rows of the trigger's who-pays changes on the line, one per payer. <see cref="PayerChanges"/> groups them
    /// into whole splits.
    /// </summary>
    public IReadOnlyList<FoldedPayer> Payers => _payers.AsReadOnly();

    /// <summary>
    /// Gets the trigger's who-pays changes on the line: whole splits, in the order they were added.
    /// </summary>
    public IReadOnlyList<FoldedPayerChange> PayerChanges =>
    [
        .. _payers
            .GroupBy(row => row.Sequence)
            .OrderBy(group => group.Key)
            .Select(group => new FoldedPayerChange(
                group.Key,
                [.. group.OrderBy(row => row.UserId.Value).Select(row => new Payer(row.UserId, row.Percent))]))
    ];

    /// <summary>
    /// Gets the trigger's rental shares on the line, in the order they were added.
    /// </summary>
    public IReadOnlyList<FoldedRentalShare> RentalShares => [.. _rentalShares.OrderBy(s => s.Sequence)];

    /// <summary>
    /// Whether the trigger did anything on the line.
    /// </summary>
    internal bool IsEmpty => _conditionalChanges.Count == 0 && _payers.Count == 0 && _rentalShares.Count == 0;

    internal void Add(FoldedConditionalChange change) => _conditionalChanges.Add(change);

    internal void Add(TriggeredPayerChange change) =>
        _payers.AddRange(change.Payers.Select(payer => new FoldedPayer(change.Sequence, payer.UserId, payer.Percent)));

    internal void Add(TriggeredRentalShare share) =>
        _rentalShares.Add(new FoldedRentalShare(share.Sequence, share.RentalUnitId, share.Percent));
}

/// <summary>
/// A conditional change a folded trigger had on a line: a percentage or an amount, never both.
/// </summary>
public sealed class FoldedConditionalChange
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal FoldedConditionalChange(int position, decimal? percent, Money? amount)
    {
        Position = position;
        Percent = percent;
        Amount = amount;
    }

    /// <summary>
    /// Gets where the change was among the line's conditional changes.
    /// </summary>
    public int Position { get; }

    /// <summary>
    /// Gets the percentage the amount rose by (or fell by, when negative), or <see langword="null"/> for an amount.
    /// </summary>
    public decimal? Percent { get; }

    /// <summary>
    /// Gets the amount the line rose by (or fell by, when negative), or <see langword="null"/> for a percentage.
    /// </summary>
    public Money? Amount { get; }
}

/// <summary>
/// One payer's share in a folded who-pays change. The rows that share a <see cref="Sequence"/> are its whole split.
/// </summary>
public sealed class FoldedPayer
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal FoldedPayer(int sequence, UserId userId, int percent)
    {
        Sequence = sequence;
        UserId = userId;
        Percent = percent;
    }

    /// <summary>
    /// Gets the order the change was added in on its line.
    /// </summary>
    public int Sequence { get; }

    /// <summary>
    /// Gets the member who paid.
    /// </summary>
    public UserId UserId { get; }

    /// <summary>
    /// Gets the share they paid, a whole percentage from 1 to 100.
    /// </summary>
    public int Percent { get; }
}

/// <summary>
/// A folded who-pays change: a whole split that started in its trigger's month.
/// </summary>
/// <param name="Sequence">The order it was added in on its line.</param>
/// <param name="Payers">The split.</param>
public sealed record FoldedPayerChange(int Sequence, IReadOnlyList<Payer> Payers);

/// <summary>
/// A rental unit's share a folded trigger started on a line.
/// </summary>
public sealed class FoldedRentalShare
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal FoldedRentalShare(int sequence, RentalUnitId rentalUnitId, decimal percent)
    {
        Sequence = sequence;
        RentalUnitId = rentalUnitId;
        Percent = percent;
    }

    /// <summary>
    /// Gets the order the share was added in on its line.
    /// </summary>
    public int Sequence { get; }

    /// <summary>
    /// Gets the rental unit the share belongs to.
    /// </summary>
    public RentalUnitId RentalUnitId { get; }

    /// <summary>
    /// Gets the percentage of the line, from 0 to 100, that belonged to the unit.
    /// </summary>
    public decimal Percent { get; }
}
