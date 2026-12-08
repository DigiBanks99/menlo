using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Common.ValueObjects;

/// <summary>
/// Tests for how AuditInfo applies a stamp.
/// </summary>
public sealed class AuditInfoTests
{
    private static readonly DateTimeOffset First = new(2026, 11, 15, 8, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = First.AddHours(2);

    [Test]
    public void GivenNewAuditInfo_WhenCreateIsApplied_ThenCreatedAndModifiedComeFromTheStamp()
    {
        UserId actor = UserId.NewId();

        AuditInfo result = default(AuditInfo).Apply(new AuditStamp(actor, First), AuditOperation.Create);

        result.ShouldBe(new AuditInfo(actor, First, actor, First));
    }

    [Test]
    public void GivenCreatedAuditInfo_WhenUpdateIsApplied_ThenOnlyModifiedChanges()
    {
        UserId creator = UserId.NewId();
        UserId editor = UserId.NewId();
        AuditInfo created = new(creator, First, creator, First);

        AuditInfo result = created.Apply(new AuditStamp(editor, Later), AuditOperation.Update);

        result.ShouldBe(new AuditInfo(creator, First, editor, Later));
    }

    [Test]
    public void GivenNewAuditInfo_WhenUpdateIsApplied_ThenCreatedStaysEmpty()
    {
        UserId actor = UserId.NewId();

        AuditInfo result = default(AuditInfo).Apply(new AuditStamp(actor, First), AuditOperation.Update);

        result.ShouldBe(new AuditInfo(null, null, actor, First));
    }
}
