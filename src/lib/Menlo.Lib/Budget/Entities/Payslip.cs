using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// One of a member's payslips: the earnings, contributions, deductions and tax that make up what they are paid. A
/// member can have several, such as one per employer. A payslip is part of its budget and is only changed through it.
/// Its lines are budget lines that carry a <see cref="PayslipKind"/>, and its net pay is a line of its own, made with
/// the payslip.
/// </summary>
public sealed class Payslip : IEntity<PayslipId>, IAuditable
{
    /// <summary>The longest name a payslip can have.</summary>
    public const int MaxNameLength = 90;

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Payslip(
        PayslipId id,
        BudgetId budgetId,
        UserId ownerId,
        string name,
        LineId netPayLineId,
        UserId? createdBy,
        DateTimeOffset? createdAt,
        UserId? modifiedBy,
        DateTimeOffset? modifiedAt)
    {
        Id = id;
        BudgetId = budgetId;
        OwnerId = ownerId;
        Name = name;
        NetPayLineId = netPayLineId;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        ModifiedBy = modifiedBy;
        ModifiedAt = modifiedAt;
    }

    /// <summary>
    /// Gets the unique identifier for this payslip.
    /// </summary>
    public PayslipId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this payslip belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets the member the payslip belongs to.
    /// </summary>
    public UserId OwnerId { get; }

    /// <summary>
    /// Gets the payslip's name, a label such as "Main job".
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// Gets the ID of the payslip's net pay, a line made with the payslip.
    /// </summary>
    public LineId NetPayLineId { get; }

    /// <inheritdoc />
    public UserId? CreatedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt { get; private set; }

    /// <inheritdoc />
    public UserId? ModifiedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt { get; private set; }

    /// <summary>
    /// Makes a payslip for a budget. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static Payslip Create(BudgetId budgetId, UserId ownerId, string name, LineId netPayLineId) => new(
        id: PayslipId.NewId(),
        budgetId: budgetId,
        ownerId: ownerId,
        name: name,
        netPayLineId: netPayLineId,
        createdBy: null,
        createdAt: null,
        modifiedBy: null,
        modifiedAt: null);

    /// <summary>
    /// Renames the payslip. Only the budget calls this, once it has checked the name.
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
