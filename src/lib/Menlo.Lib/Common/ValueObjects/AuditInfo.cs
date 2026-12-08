using Menlo.Lib.Common.Enums;

namespace Menlo.Lib.Common.ValueObjects;

/// <summary>
/// Holds who created and last modified an entity, and when. An auditable entity keeps one of these
/// and applies the save's <see cref="AuditStamp"/> to it, so the create/update rule lives in one place.
/// </summary>
/// <param name="CreatedBy">The user who created the entity. Null until it is audited with <see cref="AuditOperation.Create"/>.</param>
/// <param name="CreatedAt">When the entity was created (UTC). Null until it is audited with <see cref="AuditOperation.Create"/>.</param>
/// <param name="ModifiedBy">The user who last modified the entity. Set on both create and update.</param>
/// <param name="ModifiedAt">When the entity was last modified (UTC). Set on both create and update.</param>
public readonly record struct AuditInfo(
    UserId? CreatedBy,
    DateTimeOffset? CreatedAt,
    UserId? ModifiedBy,
    DateTimeOffset? ModifiedAt)
{
    /// <summary>
    /// Returns the audit fields after the operation. A create sets created and modified from the one stamp;
    /// an update sets only modified.
    /// </summary>
    /// <param name="stamp">The stamp of the save.</param>
    /// <param name="operation">The kind of save.</param>
    public AuditInfo Apply(AuditStamp stamp, AuditOperation operation) => operation == AuditOperation.Create
        ? new AuditInfo(stamp.ActorId, stamp.Timestamp, stamp.ActorId, stamp.Timestamp)
        : this with { ModifiedBy = stamp.ActorId, ModifiedAt = stamp.Timestamp };
}
