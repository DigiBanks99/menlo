using Menlo.Application.Common;
using Menlo.DemoHousehold;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TUnit.Core.Interfaces;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// The made-up household in a database of its own on the server of <see cref="PostgresApiFixture"/>, because Insights
/// reads every year and statement there is. Tests only read it.
/// </summary>
public sealed class InsightsFixture : IAsyncInitializer
{
    private const string EmptyDatabase = "menlo-insights-empty";

    private static readonly DateTimeOffset Now = new(MadeUpHousehold.TestDate.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero);

    /// <summary>The server.</summary>
    [ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
    public PostgresApiFixture Server { get; init; } = null!;

    /// <summary>The app on the made-up household, on its test date.</summary>
    /// <param name="now">Another moment.</param>
    /// <param name="role">The role of who is signed in.</param>
    public PostgresTestWebApplicationFactory CreateFactory(DateTimeOffset? now = null, string role = "Menlo.User") =>
        FactoryFor(DemoDatabase.Name, now ?? Now, role);

    /// <summary>The app on a database with no budgets and no statements.</summary>
    public PostgresTestWebApplicationFactory CreateEmptyFactory() => FactoryFor(EmptyDatabase, Now, "Menlo.User");

    public async Task InitializeAsync()
    {
        await using PostgresTestWebApplicationFactory filled = CreateFactory();
        await using AsyncServiceScope scope = filled.Services.CreateAsyncScope();
        await ActivatorUtilities.CreateInstance<DemoDatabase>(scope.ServiceProvider)
            .FillAsync(MadeUpHousehold.Tuning(MadeUpHousehold.TestDate), Environments.Development, CancellationToken.None);

        await using PostgresTestWebApplicationFactory empty = CreateEmptyFactory();
        await using AsyncServiceScope emptyScope = empty.Services.CreateAsyncScope();
        await emptyScope.ServiceProvider.GetRequiredService<MenloDbContext>().Database.MigrateAsync();
    }

    private PostgresTestWebApplicationFactory FactoryFor(string database, DateTimeOffset now, string role) => new()
    {
        Now = now,
        MenloConnectionString = new NpgsqlConnectionStringBuilder(Server.ConnectionString) { Database = database }.ConnectionString,
        SkipMigration = true,
        UseRealUserProvisioning = true,
        UserRoles = [role],
        ConfigurationOverrides = new Dictionary<string, string?> { ["Features:Budget"] = "true" }
    };
}
