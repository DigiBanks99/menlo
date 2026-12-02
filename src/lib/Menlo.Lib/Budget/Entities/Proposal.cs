using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// A named set of uncommitted changes to the plan: it can be kept, switched on to preview its effect, committed or
/// dropped. A proposal is part of its budget and is only changed through it. Which proposal a member is working on is
/// session state, not part of the proposal.
/// </summary>
public sealed class Proposal : IEntity<ProposalId>, IAuditable
{
    /// <summary>The longest name a proposal can have.</summary>
    public const int MaxNameLength = 90;

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Proposal(
        ProposalId id,
        BudgetId budgetId,
        string name,
        UserId? createdBy,
        DateTimeOffset? createdAt,
        UserId? modifiedBy,
        DateTimeOffset? modifiedAt)
    {
        Id = id;
        BudgetId = budgetId;
        Name = name;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        ModifiedBy = modifiedBy;
        ModifiedAt = modifiedAt;
    }

    /// <summary>
    /// Gets the unique identifier for this proposal.
    /// </summary>
    public ProposalId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this proposal belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets the proposal's name, a label such as "Move to the new school".
    /// </summary>
    public string Name { get; private set; }

    /// <inheritdoc />
    public UserId? CreatedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt { get; private set; }

    /// <inheritdoc />
    public UserId? ModifiedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt { get; private set; }

    /// <summary>
    /// Makes a proposal. Only the budget calls this, once it has checked the name.
    /// </summary>
    internal static Proposal Create(BudgetId budgetId, string name) => new(
        id: ProposalId.NewId(),
        budgetId: budgetId,
        name: name,
        createdBy: null,
        createdAt: null,
        modifiedBy: null,
        modifiedAt: null);

    /// <summary>
    /// Makes next year's copy of the proposal. Only the budget calls this.
    /// </summary>
    internal Proposal CopyToNextYear(BudgetId budgetId) => Create(budgetId, Name);

    /// <summary>
    /// Renames the proposal. Only the budget calls this, once it has checked the name.
    /// </summary>
    internal void Rename(string name) => Name = name;

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation)
    {
        AuditStamp stamp = factory.CreateStamp();
        if (operation == AuditOperation.Create)
        {
            CreatedBy = stamp.ActorId;
            CreatedAt = stamp.Timestamp;
        }

        ModifiedBy = stamp.ActorId;
        ModifiedAt = stamp.Timestamp;
    }
}
