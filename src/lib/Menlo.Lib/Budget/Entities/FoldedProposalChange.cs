using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// A conditional change that year copy dismissed from a proposal because its trigger had happened and was folded into
/// the baseline. It remembers where the change was, so it can go back. It is part of next year's budget and is only
/// written by year copy.
/// </summary>
public sealed class FoldedProposalChange : IEntity<FoldedProposalChangeId>, IAuditable
{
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
        decimal? percent,
        Money? amount)
    {
        Id = id;
        BudgetId = budgetId;
        ProposalId = proposalId;
        LineId = lineId;
        FoldedTriggerId = foldedTriggerId;
        Position = position;
        Percent = percent;
        Amount = amount;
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
    /// Gets the percentage the change rose by, or <see langword="null"/> when it was an amount.
    /// </summary>
    public decimal? Percent { get; }

    /// <summary>
    /// Gets the amount the change rose by, or <see langword="null"/> when it was a percentage.
    /// </summary>
    public Money? Amount { get; }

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
    /// Records a conditional change year copy dismissed from a proposal. Only year copy calls this.
    /// </summary>
    internal static FoldedProposalChange Create(
        BudgetId budgetId,
        ProposalId proposalId,
        LineId lineId,
        FoldedTriggerId foldedTriggerId,
        ProposalChange dismissed) => new(
            id: FoldedProposalChangeId.NewId(),
            budgetId: budgetId,
            proposalId: proposalId,
            lineId: lineId,
            foldedTriggerId: foldedTriggerId,
            position: dismissed.Position,
            percent: dismissed.Percent,
            amount: dismissed.Amount);

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
