using Menlo.Application.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Tests.Infrastructure;

[ClassDataSource<InterceptorPersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("InterceptorPersistence")]
public sealed class PersistenceInterceptorIntegrationTests(InterceptorPersistenceFixture fixture)
{
    [Test]
    public async Task SaveChangesAsync_WithNewAuditableEntity()
    {
        await ResetDatabaseAsync();
        DateTimeOffset savedAt = fixture.Clock.GetUtcNow();

        await using InterceptorTestDbContext writeContext = CreateContext();
        TestAuditableEntity entity = new()
        {
            Name = "New entity"
        };

        writeContext.AuditableEntities.Add(entity);
        await writeContext.SaveChangesAsync(TestContext.Current!.Execution.CancellationToken);

        await using InterceptorTestDbContext readContext = CreateContext();
        TestAuditableEntity? persistedEntity = await readContext.AuditableEntities
            .SingleOrDefaultAsync(x => x.Id == entity.Id, TestContext.Current!.Execution.CancellationToken);

        ItShouldHavePersistedAuditableEntity(persistedEntity);
        ItShouldHaveCreatedAuditFields(persistedEntity, savedAt);
        ItShouldHaveModifiedAuditFields(persistedEntity, savedAt);
    }

    [Test]
    public async Task SaveChangesAsync_WithModifiedAuditableEntity()
    {
        await ResetDatabaseAsync();

        await using InterceptorTestDbContext seedContext = CreateContext();
        TestAuditableEntity entity = new()
        {
            Name = "Before update"
        };
        seedContext.AuditableEntities.Add(entity);
        await seedContext.SaveChangesAsync(TestContext.Current!.Execution.CancellationToken);

        Guid entityId = entity.Id;
        Menlo.Lib.Common.ValueObjects.UserId? createdBy = entity.CreatedBy;
        DateTimeOffset? createdAt = entity.CreatedAt;
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        DateTimeOffset updatedAt = fixture.Clock.GetUtcNow();

        await using InterceptorTestDbContext updateContext = CreateContext();
        TestAuditableEntity entityToUpdate = await updateContext.AuditableEntities
            .SingleAsync(x => x.Id == entityId, TestContext.Current!.Execution.CancellationToken);
        entityToUpdate.Name = "After update";
        await updateContext.SaveChangesAsync(TestContext.Current!.Execution.CancellationToken);

        await using InterceptorTestDbContext readContext = CreateContext();
        TestAuditableEntity? persistedEntity = await readContext.AuditableEntities
            .SingleOrDefaultAsync(x => x.Id == entityId, TestContext.Current!.Execution.CancellationToken);

        ItShouldHavePersistedUpdatedEntity(persistedEntity);
        ItShouldHavePreservedCreatedAuditFields(persistedEntity, createdBy, createdAt);
        ItShouldHaveRefreshedModifiedAuditFields(persistedEntity, updatedAt);
    }

    [Test]
    public async Task SaveChangesAsync_WithDeletedSoftDeletableEntity()
    {
        await ResetDatabaseAsync();

        await using InterceptorTestDbContext seedContext = CreateContext();
        TestSoftDeletableEntity entity = new()
        {
            Name = "Soft deletable"
        };
        seedContext.SoftDeletableEntities.Add(entity);
        await seedContext.SaveChangesAsync(TestContext.Current!.Execution.CancellationToken);

        Guid entityId = entity.Id;
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        DateTimeOffset deletedAt = fixture.Clock.GetUtcNow();

        await using InterceptorTestDbContext deleteContext = CreateContext();
        TestSoftDeletableEntity entityToDelete = await deleteContext.SoftDeletableEntities
            .SingleAsync(x => x.Id == entityId, TestContext.Current!.Execution.CancellationToken);
        deleteContext.SoftDeletableEntities.Remove(entityToDelete);
        await deleteContext.SaveChangesAsync(TestContext.Current!.Execution.CancellationToken);

        await using InterceptorTestDbContext readContext = CreateContext();
        TestSoftDeletableEntity? persistedEntity = await readContext.SoftDeletableEntities
            .SingleOrDefaultAsync(x => x.Id == entityId, TestContext.Current!.Execution.CancellationToken);

        ItShouldHaveRetainedSoftDeletedRow(persistedEntity);
        ItShouldHaveMarkedEntityAsDeleted(persistedEntity);
        ItShouldHaveRecordedDeleteAuditFields(persistedEntity, deletedAt);
    }

    private InterceptorTestDbContext CreateContext()
    {
        return InterceptorTestDbContextFactory.Create(fixture.Services, fixture.ConnectionString);
    }

    private async Task ResetDatabaseAsync()
    {
        await using InterceptorTestDbContext context = CreateContext();
        await context.Database.EnsureCreatedAsync(TestContext.Current!.Execution.CancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE test_soft_deletable_entities, test_auditable_entities",
            TestContext.Current!.Execution.CancellationToken);
    }

    private static void ItShouldHavePersistedAuditableEntity(TestAuditableEntity? persistedEntity)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.Name.ShouldBe("New entity");
    }

    private static void ItShouldHaveCreatedAuditFields(TestAuditableEntity? persistedEntity, DateTimeOffset savedAt)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId);
        persistedEntity.CreatedAt.ShouldBe(savedAt);
    }

    private static void ItShouldHaveModifiedAuditFields(TestAuditableEntity? persistedEntity, DateTimeOffset savedAt)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.ModifiedBy.ShouldBe(TestAuditStampFactory.TestUserId);
        persistedEntity.ModifiedAt.ShouldBe(savedAt);
    }

    private static void ItShouldHavePersistedUpdatedEntity(TestAuditableEntity? persistedEntity)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.Name.ShouldBe("After update");
    }

    private static void ItShouldHavePreservedCreatedAuditFields(
        TestAuditableEntity? persistedEntity,
        Menlo.Lib.Common.ValueObjects.UserId? createdBy,
        DateTimeOffset? createdAt)
    {
        persistedEntity.ShouldNotBeNull();
        createdAt.ShouldNotBeNull();
        persistedEntity.CreatedBy.ShouldBe(createdBy);
        persistedEntity.CreatedAt.ShouldNotBeNull();
        persistedEntity.CreatedAt.ShouldBe(createdAt);
    }

    private static void ItShouldHaveRefreshedModifiedAuditFields(
        TestAuditableEntity? persistedEntity,
        DateTimeOffset updatedAt)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.ModifiedBy.ShouldBe(TestAuditStampFactory.TestUserId);
        persistedEntity.ModifiedAt.ShouldBe(updatedAt);
    }

    private static void ItShouldHaveRetainedSoftDeletedRow(TestSoftDeletableEntity? persistedEntity)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.Name.ShouldBe("Soft deletable");
    }

    private static void ItShouldHaveMarkedEntityAsDeleted(TestSoftDeletableEntity? persistedEntity)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.IsDeleted.ShouldBeTrue();
    }

    private static void ItShouldHaveRecordedDeleteAuditFields(TestSoftDeletableEntity? persistedEntity, DateTimeOffset deletedAt)
    {
        persistedEntity.ShouldNotBeNull();
        persistedEntity.DeletedBy.ShouldBe(TestAuditStampFactory.TestUserId);
        persistedEntity.DeletedAt.ShouldBe(deletedAt);
    }
}
