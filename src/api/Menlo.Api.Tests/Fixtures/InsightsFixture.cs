using Menlo.Application.Common;
using Menlo.DemoHousehold;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TUnit.Core.Interfaces;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// The made-up household in a database of its own on the server of <see cref="PostgresApiFixture"/>, because Insights
/// reads every year and statement there is. Tests only read it; one that changes something takes a copy.
/// </summary>
public sealed class InsightsFixture : IAsyncInitializer
{
    private const string EmptyDatabase = "menlo-insights-empty";

    // Nothing connects to it, so that it can always be copied
    private const string Original = "menlo-insights-original";

    private static readonly DateTimeOffset Now = new(MadeUpHousehold.TestDate.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero);

    /// <summary>The server.</summary>
    [ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
    public PostgresApiFixture Server { get; init; } = null!;

    /// <summary>The app on the made-up household, on its test date.</summary>
    /// <param name="now">Another moment.</param>
    /// <param name="role">The role of who is signed in.</param>
    /// <param name="configureServices">Replaces services.</param>
    public PostgresTestWebApplicationFactory CreateFactory(
        DateTimeOffset? now = null,
        string role = "Menlo.User",
        Action<IServiceCollection>? configureServices = null) =>
        FactoryFor(DemoDatabase.Name, now ?? Now, role, configureServices);

    /// <summary>Copies the made-up household to a database that only one test uses.</summary>
    /// <returns>The database's name, for <see cref="CreateFactoryOn"/>.</returns>
    public Task<string> CopyAsync() => CopyAsync(Original, $"menlo-insights-{Guid.NewGuid():N}");

    /// <summary>The app on a copy, on the household's test date.</summary>
    /// <param name="copy">The name from <see cref="CopyAsync()"/>.</param>
    /// <param name="user">Who is signed in.</param>
    /// <param name="clock">A clock in the place of one that stands still.</param>
    /// <param name="configureServices">Replaces services.</param>
    /// <param name="configuration">Settings besides the budget's flag.</param>
    public PostgresTestWebApplicationFactory CreateFactoryOn(
        string copy,
        string user = "Wilma",
        TimeProvider? clock = null,
        Action<IServiceCollection>? configureServices = null,
        IReadOnlyDictionary<string, string?>? configuration = null) => new()
        {
            Now = clock is null ? Now : null,
            ConfigureTestServices = services =>
            {
                if (clock is not null)
                {
                    services.Replace(ServiceDescriptor.Singleton(clock));
                }

                configureServices?.Invoke(services);
            },
            MenloConnectionString = ConnectionStringOf(copy),
            SkipMigration = true,
            UseRealUserProvisioning = true,
            UseRealStampFactories = true,
            UserId = user,
            UserEmail = $"{user}@menlo.app",
            UserDisplayName = user,
            ConfigurationOverrides = new Dictionary<string, string?>(configuration ?? new Dictionary<string, string?>()) { ["Features:Budget"] = "true" }
        };

    /// <summary>The app on a database with no budgets and no statements.</summary>
    public PostgresTestWebApplicationFactory CreateEmptyFactory() => FactoryFor(EmptyDatabase, Now, "Menlo.User");

    public async Task InitializeAsync()
    {
        await using PostgresTestWebApplicationFactory filled = CreateFactory();
        await using AsyncServiceScope scope = filled.Services.CreateAsyncScope();
        await ActivatorUtilities.CreateInstance<DemoDatabase>(scope.ServiceProvider)
            .FillAsync(MadeUpHousehold.Tuning(MadeUpHousehold.TestDate), Environments.Development, CancellationToken.None);
        NpgsqlConnection.ClearAllPools();
        await CopyAsync(DemoDatabase.Name, Original);

        await using PostgresTestWebApplicationFactory empty = CreateEmptyFactory();
        await using AsyncServiceScope emptyScope = empty.Services.CreateAsyncScope();
        await emptyScope.ServiceProvider.GetRequiredService<MenloDbContext>().Database.MigrateAsync();
    }

    private PostgresTestWebApplicationFactory FactoryFor(
        string database,
        DateTimeOffset now,
        string role,
        Action<IServiceCollection>? configureServices = null) => new()
        {
            ConfigureTestServices = configureServices,
            Now = now,
            MenloConnectionString = ConnectionStringOf(database),
            SkipMigration = true,
            UseRealUserProvisioning = true,
            UserRoles = [role],
            ConfigurationOverrides = new Dictionary<string, string?> { ["Features:Budget"] = "true" }
        };

    private string ConnectionStringOf(string database) =>
        new NpgsqlConnectionStringBuilder(Server.ConnectionString) { Database = database }.ConnectionString;

    private async Task<string> CopyAsync(string original, string copy)
    {
        await using NpgsqlConnection connection = new(Server.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new($"CREATE DATABASE \"{copy}\" TEMPLATE \"{original}\"", connection);
        await command.ExecuteNonQueryAsync();
        return copy;
    }
}
