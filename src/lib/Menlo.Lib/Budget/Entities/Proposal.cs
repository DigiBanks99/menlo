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

    private readonly List<ProposalChange> _changes = [];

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

    /// <summary>
    /// Gets the changes staged into the proposal, in the order they were staged.
    /// </summary>
    public IReadOnlyList<ProposalChange> Changes => [.. _changes.OrderBy(change => change.Position)];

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
    /// Makes next year's copy of the proposal, without its changes, which the budget carries. Only the budget calls
    /// this.
    /// </summary>
    internal Proposal CopyToNextYear(BudgetId budgetId) => Create(budgetId, Name);

    /// <summary>
    /// Stages a change, which stays until it is taken out. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal void Stage(ProposalChange change)
    {
        change.Place(_changes.Count == 0 ? 1 : _changes.Max(c => c.Position) + 1);
        _changes.Add(change);
    }

    /// <summary>
    /// Takes a change out of the proposal. Only the budget calls this.
    /// </summary>
    /// <returns>Whether the proposal had it.</returns>
    internal bool TakeOut(ProposalChangeId id) => _changes.RemoveAll(c => c.Id == id) > 0;

    /// <summary>
    /// Takes out every change that names a line, because the line has gone, and the line's own staging when it is a
    /// new line. Only the budget calls this.
    /// </summary>
    internal void TakeOutLine(LineId lineId) => _changes.RemoveAll(c => c.Target == lineId);

    /// <summary>
    /// Adds a copy of a change carried from last year's proposal. Only the budget calls this.
    /// </summary>
    internal void CarryChange(ProposalChange change) => Stage(change);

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
