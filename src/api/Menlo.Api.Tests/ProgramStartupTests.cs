using Menlo.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using Testcontainers.PostgreSql;

namespace Menlo.Api.Tests;

public sealed class ProgramStartupTests : TestFixture
{
    [Test]
    public async Task CreateClient_WithStartupMigrationEnabled()
    {
        await using PostgreSqlContainer container = new PostgreSqlBuilder("postgres:17")
            .Build();
        await container.StartAsync(TestContext.Current!.Execution.CancellationToken);

        using TestWebApplicationFactory factory = new()
        {
            MenloConnectionString = $"{container.GetConnectionString()};SSL Mode=Disable",
            SkipMigration = false
        };
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/ai/health", TestContext.Current!.Execution.CancellationToken);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        MenloDbContext db = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        IEnumerable<string> appliedMigrations = await db.Database.GetAppliedMigrationsAsync(TestContext.Current!.Execution.CancellationToken);

        ItShouldHaveSucceeded(response);
        ItShouldContainInitialCreateMigration(appliedMigrations);
    }

    [Test]
    public void CreateClient_WithMissingConnectionString()
    {
        using TestWebApplicationFactory factory = new()
        {
            MenloConnectionString = null,
            SkipMigration = false
        };

        Action act = () =>
        {
            using HttpClient client = factory.CreateClient();
            _ = client.GetAsync("/api/ai/health", TestContext.Current!.Execution.CancellationToken).GetAwaiter().GetResult();
        };

        InvalidOperationException exception = act.ShouldThrow<InvalidOperationException>();

        ItShouldMentionMissingConnectionString(exception);
    }

    [Test]
    public void CreateClient_WithInvalidAuthenticationConfiguration()
    {
        using StartupFailures failures = new();
        using TestWebApplicationFactory factory = new()
        {
            ConfigureTestServices = services => services.AddSingleton<ILoggerProvider>(failures),
            ConfigurationOverrides = new Dictionary<string, string?>
            {
                ["AzureAd:Instance"] = string.Empty,
                ["AzureAd:TenantId"] = string.Empty,
                ["AzureAd:ClientId"] = string.Empty,
                ["AzureAd:ClientSecret"] = string.Empty
            }
        };

        Action act = () =>
        {
            using HttpClient client = factory.CreateClient();
            _ = client.GetAsync("/auth/user", TestContext.Current!.Execution.CancellationToken).GetAwaiter().GetResult();
        };

        // The failed host is disposed on its own thread, so CreateClient throws either the validation failure or an
        // ObjectDisposedException. The host logs the failure before it is disposed.
        act.ShouldThrow<Exception>();
        OptionsValidationException exception = failures.Exceptions.OfType<OptionsValidationException>().ShouldHaveSingleItem();

        ItShouldIncludeAuthenticationValidationFailures(exception);
    }

    private static void ItShouldContainInitialCreateMigration(IEnumerable<string> appliedMigrations)
    {
        appliedMigrations.ShouldContain(migration => migration.Contains("InitialCreate"),
            "Application startup should apply the existing EF Core migrations.");
    }

    private static void ItShouldMentionMissingConnectionString(InvalidOperationException exception)
    {
        exception.Message.ShouldContain("Connection string 'menlo' is not configured.");
    }

    private static void ItShouldIncludeAuthenticationValidationFailures(OptionsValidationException exception)
    {
        exception.Failures.ShouldContain("Instance is required.");
        exception.Failures.ShouldContain("TenantId is required.");
        exception.Failures.ShouldContain("ClientId is required.");
        exception.Failures.ShouldContain("Either ClientSecret or ClientCertificates is required.");
    }

    private sealed class StartupFailures : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<Exception> Exceptions { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null)
            {
                Exceptions.Enqueue(exception);
            }
        }

        public void Dispose()
        {
        }
    }
}
