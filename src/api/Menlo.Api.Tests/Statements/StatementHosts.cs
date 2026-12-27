using Menlo.Api.Tests.Fixtures;
using Npgsql;

namespace Menlo.Api.Tests.Statements;

/// <summary>
/// An API host on the shared database for tests of the statements pages.
/// </summary>
internal static class StatementHosts
{
    /// <summary>The wrong password first, so every upload that works shows the second one is tried.</summary>
    public static readonly string[] Passwords = ["not-this-one", TestStatement.Password];

    /// <summary>
    /// Creates the host with no statements or receipts in the database: the pages count them together, so tests that use
    /// either run one at a time. A test that puts statements there first keeps them.
    /// </summary>
    public static PostgresTestWebApplicationFactory Create(PostgresApiFixture fixture, bool budgetEnabled = true, string[]? passwords = null, bool keepStatements = false)
    {
        if (!keepStatements)
        {
            using NpgsqlConnection connection = new(fixture.ConnectionString);
            connection.Open();
            using NpgsqlCommand truncate = connection.CreateCommand();
            truncate.CommandText = "TRUNCATE financial.statements, financial.receipts CASCADE";
            truncate.ExecuteNonQuery();
        }

        Dictionary<string, string?> settings = new() { ["Features:Budget"] = budgetEnabled ? "true" : "false" };
        foreach ((int index, string password) in (passwords ?? Passwords).Index())
        {
            settings[$"Menlo:Statements:Passwords:{index}"] = password;
        }

        return new PostgresTestWebApplicationFactory
        {
            MenloConnectionString = fixture.ConnectionString,
            SkipMigration = true,
            UseRealUserProvisioning = true,
            UserRoles = ["Menlo.User"],
            ConfigurationOverrides = settings
        };
    }

    /// <summary>Counts the statements in the database.</summary>
    public static async Task<long> CountAsync(PostgresApiFixture fixture, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlCommand count = connection.CreateCommand();
        count.CommandText = "SELECT count(*) FROM financial.statements";
        return (long)(await count.ExecuteScalarAsync(cancellationToken))!;
    }
}
