using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace Menlo.Api.Tests.Mcp;

/// <summary>The API with the MCP endpoint on, its bearer scheme trusting <see cref="McpTestIssuer"/>, and a fixed set of users.</summary>
internal sealed class McpTestFactory : TestWebApplicationFactory
{
    public McpTestFactory(McpTestIssuer issuer, bool mcpOn = true, params User[] users)
    {
        Issuer = issuer;
        UseTestAuthentication = false;
        ConfigurationOverrides = new Dictionary<string, string?>
        {
            ["Features:Mcp"] = mcpOn.ToString(),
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

            IUserContext userContext = Substitute.For<IUserContext>();
            DbSet<User> userSet = DbSetMock.Create(users);
            userContext.Users.Returns(userSet);
            services.RemoveAll<IUserContext>();
            services.AddScoped(_ => userContext);
            Context = userContext;
        };
    }

    public McpTestIssuer Issuer { get; }

    /// <summary>The substituted user context, to check that the connector never writes.</summary>
    public IUserContext? Context { get; private set; }
}
