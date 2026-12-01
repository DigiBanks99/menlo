using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Something the household expects to happen, such as a new job or a school starting, with a month that can move. It
/// is either still expected or realized. A trigger is part of its budget and is only changed through it.
/// </summary>
public sealed class Trigger : IEntity<TriggerId>, IAuditable
{
    /// <summary>The longest name a trigger can have.</summary>
    public const int MaxNameLength = 90;

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Trigger(
        TriggerId id,
        BudgetId budgetId,
        string name,
        int expectedMonth,
        TriggerState state,
        UserId? createdBy,
        DateTimeOffset? createdAt,
        UserId? modifiedBy,
        DateTimeOffset? modifiedAt)
    {
        Id = id;
        BudgetId = budgetId;
        Name = name;
        ExpectedMonth = expectedMonth;
        State = state;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        ModifiedBy = modifiedBy;
        ModifiedAt = modifiedAt;
    }

    /// <summary>
    /// Gets the unique identifier for this trigger.
    /// </summary>
    public TriggerId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this trigger belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets the trigger's name, a label such as "Moves to the new school".
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// Gets the month, from 1 to 12, the trigger is expected in.
    /// </summary>
    public int ExpectedMonth { get; private set; }

    /// <summary>
    /// Gets whether the trigger is still expected or has happened.
    /// </summary>
    public TriggerState State { get; private set; }

    /// <inheritdoc />
    public UserId? CreatedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt { get; private set; }

    /// <inheritdoc />
    public UserId? ModifiedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt { get; private set; }

    /// <summary>
    /// Makes a trigger that is still expected. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static Trigger Create(BudgetId budgetId, string name, int expectedMonth) => new(
        id: TriggerId.NewId(),
        budgetId: budgetId,
        name: name,
        expectedMonth: expectedMonth,
        state: TriggerState.Expected,
        createdBy: null,
        createdAt: null,
        modifiedBy: null,
        modifiedAt: null);

    /// <summary>
    /// Makes next year's copy of a trigger that is still expected, in the month given. Only the budget calls this.
    /// </summary>
    internal Trigger CopyToNextYear(BudgetId budgetId, int expectedMonth) => Create(budgetId, Name, expectedMonth);

    /// <summary>
    /// Renames the trigger. Only the budget calls this, once it has checked the name.
    /// </summary>
    internal void Rename(string name) => Name = name;

    /// <summary>
    /// Moves the trigger to another month. Only the budget calls this, once it has checked the month.
    /// </summary>
    internal void MoveTo(int month) => ExpectedMonth = month;

    /// <summary>
    /// Marks the trigger as happened. Its month stays where it is.
    /// </summary>
    internal void Realize() => State = TriggerState.Realized;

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
