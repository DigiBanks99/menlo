using Menlo.Application.Common;
using Menlo.Application.Tests.Common;
using Menlo.Lib.Common.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using System.Collections.Concurrent;
using Testcontainers.PostgreSql;
using TUnit.Core.Interfaces;

namespace Menlo.Application.Tests.Fixtures;

/// <summary>
/// Runs every migration up once and down once, and keeps a copy of the database at each of
/// <see cref="MigrationTests.RollbackTargets"/>, so that a new migration doesn't make every migration test slower.
/// </summary>
public sealed class MigrationFixture : IAsyncInitializer, IAsyncDisposable
{
    private const string Latest = "latest";
    private const string LatestCopy = "latest_copy";
    private const string RollingBack = "rolling_back";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
        .Build();

    private readonly ConcurrentDictionary<string, string> _databases = new();
    private readonly Lazy<Task> _rollback;
    private ServiceProvider _services = null!;
    private int _copies;

    public MigrationFixture() => _rollback = new Lazy<Task>(RollBackAsync);

    /// <summary>The app's services. Their context reads the database with every migration applied, which the tests share, so don't change it.</summary>
    public IServiceProvider Services => _services;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Production
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:menlo"] = ConnectionStringOf(Latest)
        });

        builder.AddMenloApplication();
        builder.Services.AddScoped<IAuditStampFactory, TestAuditStampFactory>();
        builder.Services.AddScoped<ISoftDeleteStampFactory, TestSoftDeleteStampFactory>();

        _services = builder.Services.BuildServiceProvider();

        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        context.Database.SetConnectionString(ConnectionStringOf(LatestCopy));
        await context.Database.MigrateAsync();

        // PostgreSQL can't copy a database that is in use, so the copy to roll back comes before any test connects
        await CopyAsync(LatestCopy, Latest);
    }

    /// <summary>
    /// Points a context at its own copy of the database, rolled back from the latest migration to an earlier one.
    /// </summary>
    /// <param name="context">The context, which has not opened a connection.</param>
    /// <param name="migration">The migration to roll back to, one of <see cref="MigrationTests.RollbackTargets"/>.</param>
    public async Task RollBackToAsync(MenloDbContext context, string migration)
    {
        await _rollback.Value;

        if (!_databases.TryGetValue(migration, out string? rolledBack))
        {
            throw new ArgumentException($"Add '{migration}' to {nameof(MigrationTests)}.{nameof(MigrationTests.RollbackTargets)}.", nameof(migration));
        }

        string copy = $"copy_{Interlocked.Increment(ref _copies)}";
        await CopyAsync(rolledBack, copy);
        context.Database.SetConnectionString(ConnectionStringOf(copy));
    }

    public async ValueTask DisposeAsync()
    {
        // _services is null when setup failed before building it; don't hide that failure behind a NullReferenceException.
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    private async Task RollBackAsync()
    {
        await CopyAsync(LatestCopy, RollingBack);

        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        context.Database.SetConnectionString(ConnectionStringOf(RollingBack));
        IMigrator migrator = context.Database.GetService<IMigrator>();

        // Migration ids start with their date, and "0", the empty database, sorts before them all
        foreach (string migration in MigrationTests.RollbackTargets.OrderDescending(StringComparer.Ordinal))
        {
            await migrator.MigrateAsync(migration);

            string database = $"at_{migration.Split('_')[0]}";
            await CopyAsync(RollingBack, database);
            _databases[migration] = database;
        }
    }

    private async Task CopyAsync(string from, string to)
    {
        await using NpgsqlConnection server = new(ConnectionStringOf("postgres"));
        await server.OpenAsync();
        await using NpgsqlCommand command = new($"CREATE DATABASE {to} TEMPLATE {from}", server);
        await command.ExecuteNonQueryAsync();
    }

    // Without a pool, no idle connection stays behind to block a copy
    private string ConnectionStringOf(string database) => new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
    {
        Database = database,
        SslMode = SslMode.Disable,
        Pooling = false
    }.ConnectionString;
}
