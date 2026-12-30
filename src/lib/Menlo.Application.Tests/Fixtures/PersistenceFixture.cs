using Menlo.Application.Common;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Testcontainers.PostgreSql;
using TUnit.Core.Interfaces;

namespace Menlo.Application.Tests.Fixtures;

public sealed class PersistenceFixture : IAsyncInitializer, IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
        .Build();

    private int _nextYear = 3000;

    /// <summary>The Entra tenant the app under test signs people in from.</summary>
    public const string TenantId = "test-tenant-id";

    public IServiceProvider Services { get; private set; } = null!;

    /// <summary>The app's clock. It stands still unless a test moves it.</summary>
    public FakeTimeProvider Clock { get; } = new(TestClock.Start);

    /// <summary>
    /// Takes budget years no other test gets. The test session shares this database, and it holds one budget per year, so
    /// every test that saves a budget, or needs a year with none, takes its years from here.
    /// </summary>
    /// <param name="count">How many years in a row to take: more than one for a test that copies a budget to next year.</param>
    /// <returns>The first of the years.</returns>
    public int TakeYears(int count = 1) => Interlocked.Add(ref _nextYear, count) - count;

    /// <summary>The connection string of another database on the same server. It exists once it is migrated.</summary>
    /// <param name="database">The database's name.</param>
    public string ConnectionStringOf(string database) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database, SslMode = SslMode.Disable, IncludeErrorDetail = true }.ConnectionString;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Production
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // The error detail names the row a failed save clashed with, and the rows here are only test data
            ["ConnectionStrings:menlo"] = $"{_container.GetConnectionString()};SSL Mode=Disable;Include Error Detail=true",
            ["AzureAd:TenantId"] = TenantId
        });

        builder.AddMenloApplication();
        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddScoped<IAuditStampFactory, TestAuditStampFactory>();
        builder.Services.AddScoped<ISoftDeleteStampFactory, TestSoftDeleteStampFactory>();

        Services = builder.Services.BuildServiceProvider();

        using IServiceScope scope = Services.CreateScope();
        await scope.ServiceProvider
            .GetRequiredService<MenloDbContext>()
            .Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>The moment the test clocks start at.</summary>
public static class TestClock
{
    public static readonly DateTimeOffset Start = new(2026, 11, 15, 8, 30, 0, TimeSpan.Zero);
}

/// <summary>Stamps every audit with <see cref="TestUserId"/>, at the time the app's <see cref="TimeProvider"/> reports.</summary>
public sealed class TestAuditStampFactory(TimeProvider time) : IAuditStampFactory
{
    public static readonly UserId TestUserId = UserId.NewId();

    public AuditStamp CreateStamp() => new(TestUserId, time.GetUtcNow());
}

/// <summary>Stamps every soft delete with <see cref="TestAuditStampFactory.TestUserId"/>, at the time the app's <see cref="TimeProvider"/> reports.</summary>
public sealed class TestSoftDeleteStampFactory(TimeProvider time) : ISoftDeleteStampFactory
{
    public SoftDeleteStamp CreateStamp() => new(TestAuditStampFactory.TestUserId, time.GetUtcNow());
}
