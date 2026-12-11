using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// A trigger that had happened when this budget was copied from the year before, and was folded into its baseline,
/// who pays and rental shares. It remembers the trigger's name and month as they were, and which trigger it was in the
/// year it came from. It is part of its budget and is only written by year copy.
/// </summary>
public sealed class FoldedTrigger : IEntity<FoldedTriggerId>, IAuditable
{
    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private FoldedTrigger(
        FoldedTriggerId id,
        BudgetId budgetId,
        string name,
        int expectedMonth,
        TriggerId sourceTriggerId)
    {
        Id = id;
        BudgetId = budgetId;
        Name = name;
        ExpectedMonth = expectedMonth;
        SourceTriggerId = sourceTriggerId;
    }

    /// <summary>
    /// Gets the unique identifier for this folded trigger.
    /// </summary>
    public FoldedTriggerId Id { get; }

    /// <summary>
    /// Gets the ID of the budget, next year's, that folded the trigger in.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets the trigger's name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the month, from 1 to 12, the trigger had in the year it came from.
    /// </summary>
    public int ExpectedMonth { get; }

    /// <summary>
    /// Gets the trigger's ID in the year it came from. It has no foreign key: that year's trigger may be put back, or its
    /// budget may change, and the record doesn't depend on it.
    /// </summary>
    public TriggerId SourceTriggerId { get; }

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
    /// Records a trigger year copy folded in. Only year copy calls this.
    /// </summary>
    internal static FoldedTrigger Create(BudgetId budgetId, Trigger source) => new(
        id: FoldedTriggerId.NewId(),
        budgetId: budgetId,
        name: source.Name,
        expectedMonth: source.ExpectedMonth,
        sourceTriggerId: source.Id);

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
