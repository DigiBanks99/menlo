using Menlo.AI.Interfaces;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Receipts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.ClientModel.Primitives;
using System.Globalization;

namespace Menlo.Api.Tests.Statements;

/// <summary>
/// An API host on the shared database for tests of the statements pages.
/// </summary>
internal static class StatementHosts
{
    /// <summary>The wrong password first, so every upload that works shows the second one is tried.</summary>
    public static readonly string[] Passwords = ["not-this-one", TestStatement.Password];

    /// <summary>
    /// Creates the host with no statements, receipts or purchases in the database: the pages count them together, so tests that use
    /// either run one at a time. A test that puts statements there first keeps them. With a
    /// model, the worker that suggests lines runs against it, and polls quickly.
    /// </summary>
    public static PostgresTestWebApplicationFactory Create(PostgresApiFixture fixture, bool budgetEnabled = true, string[]? passwords = null, bool keepStatements = false, ScriptedModel? model = null, TimeSpan? mappingTimeout = null, DateTimeOffset? now = null, bool matchItems = false, StandInEmbedder? embedder = null, double? minSpellingScore = null)
    {
        if (!keepStatements)
        {
            using NpgsqlConnection connection = new(fixture.ConnectionString);
            connection.Open();
            using NpgsqlCommand truncate = connection.CreateCommand();
            truncate.CommandText = "TRUNCATE financial.statements, financial.receipts, purchases.purchases, purchases.spellings, purchases.products, purchases.put_off_texts, purchases.text_vectors, purchases.matching_runs CASCADE";
            truncate.ExecuteNonQuery();
        }

        Dictionary<string, string?> settings = new()
        {
            ["Features:Budget"] = budgetEnabled ? "true" : "false",
            ["Menlo:AI:MappingTimeout"] = (mappingTimeout ?? TimeSpan.FromMilliseconds(500)).ToString("c"),
            ["Menlo:Statements:Suggesting:PollInterval"] = "00:00:00.05",
            ["Menlo:Statements:Suggesting:RetryInterval"] = "00:00:00.2"
        };
        foreach ((int index, string password) in (passwords ?? Passwords).Index())
        {
            settings[$"Menlo:Statements:Passwords:{index}"] = password;
        }

        if (minSpellingScore is { } score)
        {
            settings["Menlo:Purchases:MinSpellingScore"] = score.ToString(CultureInfo.InvariantCulture);
        }

        return new PostgresTestWebApplicationFactory
        {
            MenloConnectionString = fixture.ConnectionString,
            SkipMigration = true,
            Now = now,
            UseRealUserProvisioning = true,
            UserRoles = ["Menlo.User"],
            RunStatementSuggestionWorker = model is not null,
            RunItemMatchingWorker = matchItems,
            UseMockAiServices = model is null,
            ConfigureTestServices = services =>
            {
                if (model is not null)
                {
                    services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(model)));
                }

                if (embedder is not null)
                {
                    services.AddSingleton<IEmbedder>(embedder);
                }
            },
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
