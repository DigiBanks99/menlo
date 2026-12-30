using CSharpFunctionalExtensions;
using Menlo.AI.Interfaces;
using Menlo.Api.Purchases;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Tracing;
using Menlo.Application.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.Errors;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using NSubstitute;
using System.Diagnostics;

namespace Menlo.Api.Tests;

public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private static readonly Uri TestBaseAddress = new("https://localhost");

    /// <summary>
    /// Gets the roles to assign to the test user.
    /// </summary>
    public string[] UserRoles { get; init; } = ["Menlo.User"];

    /// <summary>
    /// Gets whether the AI services are replaced with substitutes. Turn off only to call a real model server.
    /// </summary>
    public bool UseMockAiServices { get; init; } = true;

    /// <summary>
    /// Gets whether the receipt reading worker runs. By default it doesn't, so a receipt stays Waiting for a test to check.
    /// </summary>
    public bool RunReceiptReadingWorker { get; init; }

    /// <summary>
    /// Gets whether the worker that suggests lines for statements runs. By default it doesn't, so nothing is suggested.
    /// </summary>
    public bool RunStatementSuggestionWorker { get; init; }

    /// <summary>
    /// Gets whether the worker that matches purchased items runs. By default it doesn't, so an item stays as it was saved.
    /// </summary>
    public bool RunItemMatchingWorker { get; init; }

    /// <summary>
    /// Gets a hook to add or replace services, for example to stand a stub in for the model server.
    /// </summary>
    public Action<IServiceCollection>? ConfigureTestServices { get; init; }

    /// <summary>
    /// Gets the external identifier claim value for the test user.
    /// </summary>
    public string UserId { get; init; } = Fixtures.TestAuthHandler.DefaultUserId;

    /// <summary>
    /// Gets the email claim value for the test user.
    /// </summary>
    public string UserEmail { get; init; } = Fixtures.TestAuthHandler.DefaultEmail;

    /// <summary>
    /// Gets the display name claim value for the test user.
    /// </summary>
    public string UserDisplayName { get; init; } = Fixtures.TestAuthHandler.DefaultName;

    /// <summary>
    /// Gets whether to simulate an unauthenticated user.
    /// </summary>
    public bool SimulateUnauthenticated { get; init; }

    /// <summary>
    /// Gets whether the test authentication handler should replace the production auth schemes.
    /// </summary>
    public bool UseTestAuthentication { get; init; } = true;

    /// <summary>
    /// Gets the environment name to host the API under.
    /// </summary>
    public string EnvironmentName { get; init; } = Environments.Production;

    /// <summary>
    /// Gets the content root path to use for the host.
    /// </summary>
    public string? ContentRootPath { get; init; }

    /// <summary>
    /// Gets the connection string to use for the API host. When null, the host starts
    /// without a Menlo database connection string so startup failures can be asserted.
    /// </summary>
    public string? MenloConnectionString { get; init; } = "Host=test;Database=test;Username=test;Password=test";

    /// <summary>
    /// Gets whether startup migrations should be skipped.
    /// </summary>
    public bool SkipMigration { get; init; } = true;

    /// <summary>
    /// Gets whether the real user provisioning (which needs the database) runs for <c>/api</c> calls.
    /// By default a stub stands in, so tests with no database still reach the endpoints.
    /// </summary>
    public bool UseRealUserProvisioning { get; init; }

    /// <summary>
    /// Gets whether the app's own stamp factories run. By default no-op ones stand in, which stamp a random user.
    /// </summary>
    public bool UseRealStampFactories { get; init; }

    /// <summary>
    /// Gets configuration overrides to apply after the deterministic test defaults.
    /// </summary>
    public IReadOnlyDictionary<string, string?> ConfigurationOverrides { get; init; } =
        new Dictionary<string, string?>();

    /// <summary>
    /// Gets a fixed present moment for the app's <see cref="TimeProvider"/>, so a test can pin the current month.
    /// When null, the app keeps the system clock.
    /// </summary>
    public DateTimeOffset? Now { get; init; }

    /// <summary>
    /// Allows tests to add extra app branches or endpoints without modifying production startup.
    /// </summary>
    public Action<IApplicationBuilder>? ConfigureApp { get; init; }

    /// <summary>
    /// Configures the web host for testing.
    /// This includes setting up test authentication and mock AI services.
    /// </summary>
    /// <param name="builder">The web host builder.</param>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Dictionary<string, string?> hostConfig = BuildHostConfiguration();

        builder.UseEnvironment(EnvironmentName);

        if (!string.IsNullOrWhiteSpace(ContentRootPath))
        {
            builder.UseContentRoot(ContentRootPath);
        }

        builder.UseConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(hostConfig)
            .Build());

        builder.ConfigureAppConfiguration((context, config) => config.AddInMemoryCollection());

        // Only warnings and errors: at Information every SQL command and request is logged, which buries the
        // output of a failing test in CI. The Default rule in appsettings.json outranks the minimum level, so the
        // SQL commands get their own rule
        builder.ConfigureLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Warning);
            logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        });

        builder.ConfigureServices(services =>
        {
            if (UseMockAiServices)
            {
                RemoveAiServices(services);
                AddMockAiServices(services);
            }

            if (!RunReceiptReadingWorker)
            {
                foreach (ServiceDescriptor worker in services.Where(d => d.ImplementationType == typeof(ReceiptReadingWorker)).ToList())
                {
                    services.Remove(worker);
                }
            }

            if (!RunStatementSuggestionWorker)
            {
                foreach (ServiceDescriptor worker in services.Where(d => d.ImplementationType == typeof(StatementSuggestionWorker)).ToList())
                {
                    services.Remove(worker);
                }
            }

            if (!RunItemMatchingWorker)
            {
                foreach (ServiceDescriptor worker in services.Where(d => d.ImplementationType == typeof(ItemMatchingWorker)).ToList())
                {
                    services.Remove(worker);
                }
            }

            ConfigureTestServices?.Invoke(services);

            if (!UseRealUserProvisioning)
            {
                services.AddScoped<IUserProvisioningService, StubUserProvisioningService>();
            }

            if (!UseRealStampFactories)
            {
                services.AddScoped<IAuditStampFactory, NoOpAuditStampFactory>();
                services.AddScoped<ISoftDeleteStampFactory, NoOpSoftDeleteStampFactory>();
            }

            services.PostConfigureAll<OpenIdConnectOptions>(options =>
            {
                OpenIdConnectConfiguration configuration = new()
                {
                    AuthorizationEndpoint = "https://login.test/authorize",
                    EndSessionEndpoint = "https://login.test/logout",
                    Issuer = "https://login.test/"
                };

                options.RequireHttpsMetadata = false;
                options.Configuration = configuration;
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });

            if (UseTestAuthentication)
            {
                services
                    .AddAuthentication()
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

                services.PostConfigure<AuthenticationOptions>(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                    options.DefaultScheme = TestAuthHandler.SchemeName;
                });

                services.Configure<TestAuthHandlerOptions>(options =>
                {
                    options.UserId = UserId;
                    options.Email = UserEmail;
                    options.DisplayName = UserDisplayName;
                    options.Roles = UserRoles;
                    options.SimulateUnauthenticated = SimulateUnauthenticated;
                });
            }

            if (Now is { } now)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(now));
            }

            if (ConfigureApp is not null)
            {
                services.AddSingleton<IStartupFilter>(_ => new DelegateStartupFilter(ConfigureApp));
            }
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        using Activity? activity = TestTracing.Source.StartActivity("host.create");
        return base.CreateHost(builder);
    }

    public override async ValueTask DisposeAsync()
    {
        using Activity? activity = TestTracing.Source.StartActivity("host.dispose");
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.BaseAddress = TestBaseAddress;
    }

    public new HttpClient CreateClient() =>
        CreateClient(new WebApplicationFactoryClientOptions());

    public new HttpClient CreateClient(WebApplicationFactoryClientOptions options)
    {
        if (options.BaseAddress is null || !string.Equals(options.BaseAddress.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            options.BaseAddress = TestBaseAddress;
        }

        return base.CreateClient(options);
    }

    public async Task<HttpClient> CreateAntiforgeryClientAsync(
        WebApplicationFactoryClientOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        HttpClient client = CreateClient(options ?? new WebApplicationFactoryClientOptions());
        await ConfigureAntiforgeryAsync(client, cancellationToken);
        return client;
    }

    private static async Task ConfigureAntiforgeryAsync(HttpClient client, CancellationToken cancellationToken)
    {
        HttpResponseMessage response =
            await client.GetAsync("/api/ai/health", cancellationToken);

        response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookieHeaders).ShouldBeTrue();
        cookieHeaders.ShouldNotBeNull();

        string requestTokenCookie = cookieHeaders.Single(header =>
            header.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));

        string requestToken = requestTokenCookie["XSRF-TOKEN=".Length..].Split(';', 2)[0];

        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", requestToken);
    }

    private Dictionary<string, string?> BuildHostConfiguration()
    {
        Dictionary<string, string?> hostConfig = new()
        {
            ["ASPNETCORE_ENVIRONMENT"] = EnvironmentName,
            ["Menlo:SkipMigration"] = SkipMigration.ToString(),
            ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
            ["AzureAd:TenantId"] = "test-tenant-id",
            ["AzureAd:ClientId"] = "test-client-id",
            ["AzureAd:ClientSecret"] = "test-client-secret",
            ["AzureAd:ResponseType"] = "code",
            // Placeholder: the API fails at startup without an endpoint, and the substituted AI services never call it
            ["Menlo:AI:Endpoint"] = "http://localhost:65535/v1"
        };

        if (MenloConnectionString is not null)
        {
            hostConfig["ConnectionStrings:menlo"] = MenloConnectionString;
        }

        foreach ((string key, string? value) in ConfigurationOverrides)
        {
            hostConfig[key] = value;
        }

        return hostConfig;
    }

    private static void RemoveAiServices(IServiceCollection services)
    {
        List<ServiceDescriptor> descriptors =
        [
            .. services
                .Where(d => d.ServiceType == typeof(IChatService)
                    || d.ServiceType == typeof(IVisionService)
                    || d.ServiceType == typeof(IModelProbe))
        ];

        foreach (ServiceDescriptor descriptor in descriptors)
        {
            services.Remove(descriptor);
        }
    }

    private static void AddMockAiServices(IServiceCollection services)
    {
        IChatService mockChatService = Substitute.For<IChatService>();
        mockChatService
            .GetResponseAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("AI service is working"));

        IVisionService mockVisionService = Substitute.For<IVisionService>();

        services.AddSingleton(mockChatService);
        services.AddSingleton(mockVisionService);

        // The real probe calls the placeholder endpoint whenever a page asks if the model is up, and a failed connect can
        // take its whole 3 second patience, which is most of a browser test's 5 second wait
        services.AddSingleton<IModelProbe, OfflineModelProbe>();
    }
}

internal sealed class OfflineModelProbe : IModelProbe
{
    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(false);
}

internal sealed class NoOpAuditStampFactory(TimeProvider time) : IAuditStampFactory
{
    public AuditStamp CreateStamp() => new(UserId.NewId(), time.GetUtcNow());
}

internal sealed class NoOpSoftDeleteStampFactory(TimeProvider time) : ISoftDeleteStampFactory
{
    public SoftDeleteStamp CreateStamp() => new(UserId.NewId(), time.GetUtcNow());
}

/// <summary>
/// A clock that reports the same moment until a test sets another, but keeps real timers. A whole app host needs real timers: the receipt
/// reading worker waits with <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>, and a
/// <c>FakeTimeProvider</c> only fires timers when a test advances it. Tests of a single class use <c>FakeTimeProvider</c>.
/// </summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    /// <summary>The moment it reports.</summary>
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
}

internal sealed class DelegateStartupFilter(Action<IApplicationBuilder> configureApp) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            configureApp(app);
            next(app);
        };
}

internal sealed class StubUserProvisioningService(TimeProvider time) : IUserProvisioningService
{
    public Task<Result<User, AuthError>> ProvisionAsync(
        string externalId,
        string email,
        string displayName,
        CancellationToken cancellationToken = default,
        string? previousExternalId = null) =>
        Task.FromResult(User.Create(new ExternalUserId(externalId), email, displayName, time.GetUtcNow()));
}
