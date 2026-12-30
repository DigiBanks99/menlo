using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a line of next year's budget started from, with and without the triggers folded into it: its January baseline,
/// who pays and each rental unit's share. Both are kept because last year's budget keeps changing after the copy, so
/// they can't be worked out again later. Only lines a folded trigger touched have one.
/// </summary>
public sealed class FoldedLineBase
{
    private readonly List<FoldedBasePayer> _payers = [];
    private readonly List<FoldedBaseShare> _rentalShares = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    internal FoldedLineBase(Money? unfoldedBaseline, Money? foldedBaseline, bool followedInflation)
    {
        UnfoldedBaseline = unfoldedBaseline;
        FoldedBaseline = foldedBaseline;
        FollowedInflation = followedInflation;
    }

    /// <summary>
    /// Gets the line's December baseline in the year it came from, with its dated and yearly changes applied and none of
    /// the folded conditional changes. <see langword="null"/> for an event line, which has no baseline.
    /// </summary>
    public Money? UnfoldedBaseline { get; private set; }

    /// <summary>
    /// Gets the January baseline year copy worked out, with the folded conditional changes applied and before any rise by
    /// inflation. <see langword="null"/> for an event line, which has no baseline.
    /// </summary>
    public Money? FoldedBaseline { get; private set; }

    /// <summary>
    /// Gets whether the line followed inflation at year copy. Its January baseline then keeps its
    /// <see cref="InflationRise"/> until someone types another amount.
    /// </summary>
    public bool FollowedInflation { get; }

    /// <summary>
    /// Gets the rows of the two splits, one per payer.
    /// </summary>
    public IReadOnlyList<FoldedBasePayer> Payers => _payers.AsReadOnly();

    /// <summary>
    /// Gets each rental unit's December share, with and without the folded triggers.
    /// </summary>
    public IReadOnlyList<FoldedBaseShare> RentalShares => _rentalShares.AsReadOnly();

    /// <summary>
    /// Gets the December split in the year it came from, without the folded triggers' who-pays changes.
    /// </summary>
    public IReadOnlyList<Payer> UnfoldedPayers => PayersOf(folded: false);

    /// <summary>
    /// Gets the split year copy wrote, with the folded triggers' who-pays changes.
    /// </summary>
    public IReadOnlyList<Payer> FoldedPayers => PayersOf(folded: true);

    /// <summary>
    /// Gets each rental unit's December share without the folded triggers, a unit with none at 0.
    /// </summary>
    public IReadOnlyDictionary<RentalUnitId, decimal> UnfoldedRentalShares => _rentalShares.ToDictionary(s => s.RentalUnitId, s => s.UnfoldedPercent);

    /// <summary>
    /// Gets each rental unit's share year copy wrote, with the folded triggers, a unit with none at 0.
    /// </summary>
    public IReadOnlyDictionary<RentalUnitId, decimal> FoldedRentalShares => _rentalShares.ToDictionary(s => s.RentalUnitId, s => s.FoldedPercent);

    /// <summary>
    /// Replaces the baselines, when a corrected inflation moved the one the line came from.
    /// </summary>
    internal void StartFrom(Money unfoldedBaseline, Money foldedBaseline)
    {
        UnfoldedBaseline = unfoldedBaseline;
        FoldedBaseline = foldedBaseline;
    }

    internal void Add(FoldedBasePayer payer) => _payers.Add(payer);

    internal void Add(FoldedBaseShare share) => _rentalShares.Add(share);

    private List<Payer> PayersOf(bool folded) =>
        [.. _payers.Where(p => p.Folded == folded).OrderBy(p => p.UserId.Value).Select(p => new Payer(p.UserId, p.Percent))];
}

/// <summary>
/// One payer's share in a line's split with or without the folded triggers.
/// </summary>
public sealed class FoldedBasePayer
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal FoldedBasePayer(bool folded, UserId userId, int percent)
    {
        Folded = folded;
        UserId = userId;
        Percent = percent;
    }

    /// <summary>
    /// Gets whether this is the split year copy wrote (with the triggers folded in), rather than the one without them.
    /// </summary>
    public bool Folded { get; }

    /// <summary>
    /// Gets the member who pays.
    /// </summary>
    public UserId UserId { get; }

    /// <summary>
    /// Gets the share they pay, a whole percentage from 1 to 100.
    /// </summary>
    public int Percent { get; }
}

/// <summary>
/// A rental unit's December share of a line, with and without the folded triggers.
/// </summary>
public sealed class FoldedBaseShare
{
    /// <summary>
    /// Private constructor for EF Core hydration, and for the line that makes one.
    /// </summary>
    internal FoldedBaseShare(RentalUnitId rentalUnitId, decimal unfoldedPercent, decimal foldedPercent)
    {
        RentalUnitId = rentalUnitId;
        UnfoldedPercent = unfoldedPercent;
        FoldedPercent = foldedPercent;
    }

    /// <summary>
    /// Gets the rental unit.
    /// </summary>
    public RentalUnitId RentalUnitId { get; }

    /// <summary>
    /// Gets the unit's share without the folded triggers.
    /// </summary>
    public decimal UnfoldedPercent { get; }

    /// <summary>
    /// Gets the unit's share year copy wrote.
    /// </summary>
    public decimal FoldedPercent { get; }
}
