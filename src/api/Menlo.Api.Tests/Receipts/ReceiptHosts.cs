using Menlo.Api.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.ClientModel.Primitives;

namespace Menlo.Api.Tests.Receipts;

/// <summary>
/// An API host on the shared database for tests of the receipts pages: the budget on, the time pinned, and optionally
/// the reading worker running against a stubbed model server.
/// </summary>
internal static class ReceiptHosts
{
    /// <summary>
    /// Creates the host. The receipts, statements and purchases are emptied first (tests that use them run one at a time), so no test
    /// sees another's, and the worker, when it runs, polls quickly.
    /// </summary>
    public static PostgresTestWebApplicationFactory Create(
        PostgresApiFixture fixture,
        DateTimeOffset? now = null,
        ScriptedModel? model = null,
        bool budgetEnabled = true,
        IReadOnlyDictionary<string, string?>? configuration = null,
        Action<IServiceCollection>? configureServices = null)
    {
        using (NpgsqlConnection connection = new(fixture.ConnectionString))
        {
            connection.Open();
            using NpgsqlCommand truncate = connection.CreateCommand();
            truncate.CommandText = "TRUNCATE financial.receipts, financial.statements, purchases.purchases, purchases.spellings, purchases.products, purchases.put_off_texts CASCADE";
            truncate.ExecuteNonQuery();
        }

        Dictionary<string, string?> settings = new()
        {
            ["Features:Budget"] = budgetEnabled ? "true" : "false",
            ["Menlo:AI:VisionTimeout"] = "00:00:05",
            ["Menlo:Receipts:Reading:PollInterval"] = "00:00:00.05",
            ["Menlo:Receipts:Reading:RetryInterval"] = "00:00:00.2"
        };
        foreach ((string key, string? value) in configuration ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        return new PostgresTestWebApplicationFactory
        {
            Now = now,
            MenloConnectionString = fixture.ConnectionString,
            SkipMigration = true,
            UseRealUserProvisioning = true,
            UserRoles = ["Menlo.User"],
            RunReceiptReadingWorker = model is not null,
            UseMockAiServices = model is null,
            ConfigureTestServices = services =>
            {
                configureServices?.Invoke(services);
                if (model is not null)
                {
                    services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(model)));
                }
            },
            ConfigurationOverrides = settings
        };
    }

    /// <summary>Sets a receipt's status straight in the database, to put it where a test needs it.</summary>
    public static async Task SetStatusAsync(PostgresApiFixture fixture, Guid id, string status, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlCommand update = connection.CreateCommand();
        update.CommandText = "UPDATE financial.receipts SET status = @status WHERE id = @id";
        update.Parameters.AddWithValue("status", status);
        update.Parameters.AddWithValue("id", id);
        await update.ExecuteNonQueryAsync(cancellationToken);
    }
}
