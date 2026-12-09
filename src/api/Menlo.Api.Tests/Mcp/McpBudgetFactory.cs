using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Menlo.Api.Tests.Mcp;

/// <summary>
/// The API on the shared PostgreSQL database with the MCP endpoint on, its bearer scheme trusting
/// <see cref="McpTestIssuer"/> and the app's own stamp factories, so a record shows who made it.
/// </summary>
internal sealed class McpBudgetFactory : TestWebApplicationFactory
{
    public McpBudgetFactory(McpTestIssuer issuer, string connectionString, FakeTimeProvider? clock = null)
    {
        Issuer = issuer;
        UseTestAuthentication = false;
        UseRealUserProvisioning = true;
        UseRealStampFactories = true;
        SkipMigration = true;
        MenloConnectionString = connectionString;
        ConfigurationOverrides = new Dictionary<string, string?>
        {
            ["Features:Mcp"] = "true",
            ["AzureAd:TenantId"] = McpTestIssuer.TenantId,
            ["AzureAd:ClientId"] = McpTestIssuer.Audience
        };
        ConfigureTestServices = services =>
        {
            services.PostConfigure<JwtBearerOptions>("McpBearer", options =>
            {
                options.Authority = null;
                options.RequireHttpsMetadata = false;
                options.ConfigurationManager = issuer.Configuration();
            });

            if (clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            }
        };
    }

    public McpTestIssuer Issuer { get; }

    /// <summary>Stores a member who has signed in to Menlo, with this Entra object ID.</summary>
    public async Task<User> AddMemberAsync(string oid, string displayName, CancellationToken cancellationToken)
    {
        using IServiceScope scope = Services.CreateScope();
        IUserContext users = scope.ServiceProvider.GetRequiredService<IUserContext>();
        User user = User.Create(
            new ExternalUserId(oid),
            $"{Guid.NewGuid():N}@example.com",
            displayName,
            new DateTimeOffset(2026, 11, 15, 8, 30, 0, TimeSpan.Zero)).Value;
        users.Users.Add(user);
        await users.SaveChangesAsync(cancellationToken);
        return user;
    }
}
