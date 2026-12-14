# Menlo Persistence — Code Patterns

## MenloDbContext skeleton

```csharp
// Menlo.Application/Common/MenloDbContext.cs
public sealed class MenloDbContext(DbContextOptions<MenloDbContext> options)
    : DbContext(options), IUserContext, IBudgetContext, IReceiptContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<BudgetAggregate> Budgets => Set<BudgetAggregate>();

    // Each bounded context's DbSets sit here, one slice interface per context

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Apply all IEntityTypeConfiguration<T> classes in this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MenloDbContext).Assembly);

        // Register global query filters for every ISoftDeletable entity
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType))
            {
                var parameter = Expression.Parameter(entityType.ClrType, "e");
                var body = Expression.Equal(
                    Expression.Property(parameter, nameof(ISoftDeletable.IsDeleted)),
                    Expression.Constant(false));
                modelBuilder.Entity(entityType.ClrType)
                    .HasQueryFilter(Expression.Lambda(body, parameter));
            }
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Centrally map every strongly typed ID (UserId, BudgetId, ...) to uuid
        configurationBuilder
            .Properties<UserId>()
            .HaveConversion<UserIdValueConverter>();
        // Add a converter line here for each new typed ID
    }
}
```

## DI registration (`AddMenloApplication`)

```csharp
// Menlo.Application/Common/ServiceCollectionExtensions.cs
public static class ServiceCollectionExtensions
{
    public static IHostApplicationBuilder AddMenloApplication(this IHostApplicationBuilder builder)
    {
        builder.Services
            .AddSingleton(TimeProvider.System)
            .AddScoped<CurrentUser>()
            .AddScoped<IAuditStampFactory>(sp => new AuditStampFactory(sp.ResolveCurrentUser(), sp.GetRequiredService<TimeProvider>()))
            .AddScoped<ISoftDeleteStampFactory>(sp => new SoftDeleteStampFactory(sp.ResolveCurrentUser(), sp.GetRequiredService<TimeProvider>()))
            .AddScoped<AuditingInterceptor>()
            .AddScoped<SoftDeleteInterceptor>()
            .AddDbContext<MenloDbContext>((sp, options) =>
            {
                // The connection string is read from the "menlo" connection string
                options
                    .UseNpgsql(connectionString, npgsql => npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                    .UseSnakeCaseNamingConvention()
                    .AddInterceptors(
                        sp.GetRequiredService<AuditingInterceptor>(),
                        sp.GetRequiredService<SoftDeleteInterceptor>());
            });

        // Slice interface registrations: each maps back to the same scoped MenloDbContext
        builder.Services.AddScoped<IUserContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IBudgetContext>(sp => sp.GetRequiredService<MenloDbContext>());
        builder.Services.AddScoped<IReceiptContext>(sp => sp.GetRequiredService<MenloDbContext>());

        return builder;
    }
}
```

## Slice interface (IUserContext)

```csharp
// Menlo.Application/Auth/IUserContext.cs
public interface IUserContext
{
    DbSet<User> Users { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
```

## Entity type configuration (User)

```csharp
// Menlo.Application/Auth/EntityConfigurations/UserEntityTypeConfiguration.cs
public sealed class UserEntityTypeConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users", "shared");

        // Primary key: typed ID, mapped to uuid by the central value converter
        builder.HasKey(user => user.Id);

        builder.Property(user => user.Id).ValueGeneratedNever();

        builder.Property(user => user.Email).HasMaxLength(320).IsRequired();
        builder.Property(user => user.DisplayName).HasMaxLength(200).IsRequired();

        // Audit columns (created_by, created_at, modified_by, modified_at) come from the AuditInfo value object
        builder.HasAuditInfo(user => user.AuditInfo);

        // Soft-delete columns (is_deleted, deleted_at, deleted_by)
        builder.Property(user => user.IsDeleted).HasDefaultValue(false).IsRequired();
        builder.Property(user => user.DeletedAt).IsRequired(false);
        builder.Property(user => user.DeletedBy).IsRequired(false);

        builder.HasIndex(user => user.ExternalId).IsUnique();

        builder.Ignore(user => user.DomainEvents);
    }
}
```

## AuditingInterceptor

```csharp
// Menlo.Application/Common/Interceptors/AuditingInterceptor.cs
internal sealed class AuditingInterceptor(IAuditStampFactory factory) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is null)
        {
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        foreach (EntityEntry<IAuditable> entry in eventData.Context.ChangeTracker.Entries<IAuditable>())
        {
            AuditOperation? operation = entry.State switch
            {
                EntityState.Added => AuditOperation.Create,
                EntityState.Modified => AuditOperation.Update,
                _ => null
            };

            if (operation.HasValue)
            {
                entry.Entity.Audit(factory, operation.Value);
            }
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
```

## SoftDeleteInterceptor

```csharp
// Menlo.Application/Common/Interceptors/SoftDeleteInterceptor.cs
internal sealed class SoftDeleteInterceptor(ISoftDeleteStampFactory factory) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is null)
        {
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        foreach (EntityEntry<ISoftDeletable> entry in eventData.Context.ChangeTracker
            .Entries<ISoftDeletable>()
            .Where(e => e.State == EntityState.Deleted))
        {
            entry.State = EntityState.Modified;

            ISoftDeletable deletable = entry.Entity;
            deletable.Delete(factory);
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
```

## Test fixture (TestContainers)

```csharp
// Menlo.Application.Tests/Fixtures/PersistenceFixture.cs
public sealed class PersistenceFixture : IAsyncInitializer, IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
        .Build();

    public IServiceProvider Services { get; private set; } = null!;

    /// <summary>The app's clock. It stands still unless a test moves it.</summary>
    public FakeTimeProvider Clock { get; } = new(TestClock.Start);

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Production
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:menlo"] = $"{_container.GetConnectionString()};SSL Mode=Disable",
            ["AzureAd:TenantId"] = "test-tenant-id"
        });

        builder.AddMenloApplication();
        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddScoped<IAuditStampFactory, TestAuditStampFactory>();
        builder.Services.AddScoped<ISoftDeleteStampFactory, TestSoftDeleteStampFactory>();

        Services = builder.Services.BuildServiceProvider();

        // Apply all migrations to a clean database
        using IServiceScope scope = Services.CreateScope();
        await scope.ServiceProvider
            .GetRequiredService<MenloDbContext>()
            .Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

// Test stub factories: stamp with a fixed user at the app's TimeProvider time
public sealed class TestAuditStampFactory(TimeProvider time) : IAuditStampFactory
{
    public static readonly UserId TestUserId = UserId.NewId();

    public AuditStamp CreateStamp() => new(TestUserId, time.GetUtcNow());
}

public sealed class TestSoftDeleteStampFactory(TimeProvider time) : ISoftDeleteStampFactory
{
    public SoftDeleteStamp CreateStamp() => new(TestAuditStampFactory.TestUserId, time.GetUtcNow());
}
```

## Example integration test

Tests use TUnit and Shouldly. The fixture is shared for the whole test session, and persistence tests run one at a time.

```csharp
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class UserContextTests(PersistenceFixture fixture)
{
    [Test]
    public async Task SaveChangesAsync_WithNewUser_CanBeRetrieved()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;

        using IServiceScope scope = fixture.Services.CreateScope();
        IUserContext context = scope.ServiceProvider.GetRequiredService<IUserContext>();

        User user = User.Create(new ExternalUserId("ext-123"), "test@menlo.app", "Test User", TestClock.Start).Value;
        context.Users.Add(user);
        await context.SaveChangesAsync(ct);

        // Retrieve in a fresh scope (no change tracker cache)
        using IServiceScope readScope = fixture.Services.CreateScope();
        IUserContext readContext = readScope.ServiceProvider.GetRequiredService<IUserContext>();
        User? retrieved = await readContext.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == user.Id, ct);

        retrieved.ShouldNotBeNull();
        retrieved.Email.ShouldBe("test@menlo.app");
        retrieved.CreatedAt.ShouldNotBeNull();   // AuditingInterceptor set this
        retrieved.CreatedBy.ShouldNotBeNull();
    }

    [Test]
    public async Task SaveChangesAsync_WithRemovedUser_SoftDeletesIt()
    {
        CancellationToken ct = TestContext.Current!.Execution.CancellationToken;

        using IServiceScope scope = fixture.Services.CreateScope();
        IUserContext context = scope.ServiceProvider.GetRequiredService<IUserContext>();

        User user = User.Create(new ExternalUserId("ext-soft-delete"), "soft@menlo.app", "Soft", TestClock.Start).Value;
        context.Users.Add(user);
        await context.SaveChangesAsync(ct);

        context.Users.Remove(user);
        await context.SaveChangesAsync(ct);

        // Standard query: the deleted record is filtered out
        using IServiceScope readScope = fixture.Services.CreateScope();
        IUserContext readContext = readScope.ServiceProvider.GetRequiredService<IUserContext>();
        User? found = await readContext.Users.SingleOrDefaultAsync(u => u.Id == user.Id, ct);
        found.ShouldBeNull();

        // IgnoreQueryFilters: the record is there, marked deleted
        User? deleted = await readContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == user.Id, ct);
        deleted.ShouldNotBeNull();
        deleted.IsDeleted.ShouldBeTrue();
        deleted.DeletedAt.ShouldNotBeNull();
        deleted.DeletedBy.ShouldNotBeNull();
    }
}
```

## Migration commands

```sh
# Add a new migration
dotnet ef migrations add <MigrationName> \
  --project src/lib/Menlo.Application \
  --startup-project src/api/Menlo.Api

# Apply migrations manually (usually handled by MigrateAsync() on startup)
dotnet ef database update \
  --project src/lib/Menlo.Application \
  --startup-project src/api/Menlo.Api

# Remove last migration (if not yet applied to DB)
dotnet ef migrations remove \
  --project src/lib/Menlo.Application \
  --startup-project src/api/Menlo.Api
```
