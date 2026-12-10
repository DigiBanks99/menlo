using Menlo.EvalHost;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Menlo.EvalHost;

// The eval host: Menlo on an empty, migrated test database, with the connector signed in through a test token issuer.
// It prints the connector's URL and a bearer token. Usage: dotnet run --project src/api/Menlo.EvalHost [-- <port>]
internal static class EvalHostApp
{
    public static async Task Main(string[] args)
    {
        EvalHostGuard.EnsureDevelopment(EvalHostGuard.CurrentEnvironment());

        int port = args.Length > 0 && int.TryParse(args[0], out int parsed) ? parsed : 5280;

        // MENLO_EVAL_POSTGRES: a connection string for an empty database, for machines with no container engine
        string? external = Environment.GetEnvironmentVariable("MENLO_EVAL_POSTGRES");
        await using PostgreSqlContainer? container = string.IsNullOrEmpty(external) ? new PostgreSqlBuilder("postgres:17").Build() : null;

        using CancellationTokenSource shutdown = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            shutdown.Cancel();
        };

        string connectionString;
        if (container is null)
        {
            connectionString = external!;
        }
        else
        {
            await container.StartAsync(shutdown.Token);
            connectionString = $"{container.GetConnectionString()};SSL Mode=Disable";
        }

        EvalTokenIssuer issuer = new();
        await using EvalApplicationFactory factory = new(issuer, connectionString);
        factory.UseKestrel(port);
        // Starting the host runs the migrations
        factory.StartServer();
        await factory.AddMemberAsync(shutdown.Token);

        string token = issuer.Issue(TimeProvider.System, TimeSpan.FromHours(12));
        string url = $"http://localhost:{port}/mcp";

        Console.WriteLine($"Menlo eval host is running on an empty database. Connector: {url}");
        Console.WriteLine($"Bearer token (valid for 12 hours): {token}");
        Console.WriteLine($"  claude mcp add --transport http menlo-eval {url} --header \"Authorization: Bearer {token}\"");
        Console.WriteLine("Press Ctrl+C to stop.");

        try
        {
            await Task.Delay(Timeout.Infinite, shutdown.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
