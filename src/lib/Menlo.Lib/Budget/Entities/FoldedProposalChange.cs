using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// A change that follows a trigger, a conditional change, a triggered who-pays change or a triggered rental share, that
/// year copy dismissed from a proposal because its trigger had happened and was folded in. It remembers where the change was, so it can go back. It is part of next year's budget and is only
/// written by year copy.
/// </summary>
public sealed class FoldedProposalChange : IEntity<FoldedProposalChangeId>, IAuditable
{
    private readonly List<Payer> _payers = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private FoldedProposalChange(
        FoldedProposalChangeId id,
        BudgetId budgetId,
        ProposalId proposalId,
        LineId lineId,
        FoldedTriggerId foldedTriggerId,
        int position,
        ProposalChangeKind kind,
        decimal? percent,
        Money? amount,
        RentalUnitId? rentalUnitId)
    {
        Id = id;
        BudgetId = budgetId;
        ProposalId = proposalId;
        LineId = lineId;
        FoldedTriggerId = foldedTriggerId;
        Position = position;
        Percent = percent;
        Amount = amount;
        Kind = kind;
        RentalUnitId = rentalUnitId;
    }

    /// <summary>
    /// Gets the unique identifier for this record.
    /// </summary>
    public FoldedProposalChangeId Id { get; }

    /// <summary>
    /// Gets the ID of the budget, next year's, this belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets next year's copy of the proposal the change was dismissed from.
    /// </summary>
    public ProposalId ProposalId { get; }

    /// <summary>
    /// Gets the line the change was to: next year's copy of the line, or a new line staged in the same proposal.
    /// </summary>
    public LineId LineId { get; }

    /// <summary>
    /// Gets the folded trigger the change followed.
    /// </summary>
    public FoldedTriggerId FoldedTriggerId { get; }

    /// <summary>
    /// Gets where the change was in its proposal.
    /// </summary>
    public int Position { get; }

    /// <summary>
    /// Gets the kind of change that was dismissed.
    /// </summary>
    public ProposalChangeKind Kind { get; }

    /// <summary>
    /// Gets the percentage a conditional change rose by, or a rental unit's share. It is empty for the others.
    /// </summary>
    public decimal? Percent { get; }

    /// <summary>
    /// Gets the amount a conditional change rose by, or <see langword="null"/> when it was a percentage or another kind.
    /// </summary>
    public Money? Amount { get; }

    /// <summary>
    /// Gets the rental unit of a rental share, or <see langword="null"/> for the other kinds.
    /// </summary>
    public RentalUnitId? RentalUnitId { get; }

    /// <summary>
    /// Gets who pays, for a who-pays change. It is empty for the other kinds.
    /// </summary>
    public IReadOnlyList<Payer> Payers => _payers.AsReadOnly();

    private AuditInfo _audit;

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <summary>
    /// Records a change year copy dismissed from a proposal. Only year copy calls this.
    /// </summary>
    internal static FoldedProposalChange Create(
        BudgetId budgetId,
        ProposalId proposalId,
        LineId lineId,
        FoldedTriggerId foldedTriggerId,
        ProposalChange dismissed)
    {
        FoldedProposalChange record = new(
            id: FoldedProposalChangeId.NewId(),
            budgetId: budgetId,
            proposalId: proposalId,
            lineId: lineId,
            foldedTriggerId: foldedTriggerId,
            position: dismissed.Position,
            kind: dismissed.Kind,
            percent: dismissed.Percent,
            amount: dismissed.Amount,
            rentalUnitId: dismissed.RentalUnitId);
        record._payers.AddRange(dismissed.Payers.Select(payer => payer with { }));
        return record;
    }

    /// <summary>
    /// The change as it was, following the trigger that was put back.
    /// </summary>
    internal ProposalChange Unfold(TriggerId triggerId) => Kind switch
    {
        ProposalChangeKind.TriggeredPayers => ProposalChange.TriggeredPayers(ProposalId, LineId, triggerId, _payers.Select(payer => payer with { })),
        ProposalChangeKind.TriggeredRentalShare => ProposalChange.TriggeredRentalShare(ProposalId, LineId, triggerId, RentalUnitId!.Value, Percent!.Value),
        _ => ProposalChange.ConditionalChange(ProposalId, LineId, triggerId, Percent, Amount)
    };

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
