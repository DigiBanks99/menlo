using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Menlo.EvalHost;

/// <summary>Menlo's API on a database of its own, with the connector trusting <see cref="EvalTokenIssuer"/>.</summary>
internal sealed class EvalApplicationFactory(EvalTokenIssuer issuer, string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.UseContentRoot(ApiContentRoot());
        builder.UseSetting("ConnectionStrings:menlo", connectionString);
        builder.UseSetting("Features:Mcp", "true");
        builder.UseSetting("Features:Budget", "true");
        builder.UseSetting("AzureAd:Instance", "https://login.microsoftonline.com/");
        builder.UseSetting("AzureAd:TenantId", EvalTokenIssuer.TenantId);
        builder.UseSetting("AzureAd:ClientId", EvalTokenIssuer.Audience);
        builder.UseSetting("AzureAd:ClientSecret", "eval-host-secret");
        builder.UseSetting("AzureAd:ResponseType", "code");
        // The tools never call the model; the API only needs an endpoint to start
        builder.UseSetting("Menlo:AI:Endpoint", "http://localhost:65535/v1");

        builder.ConfigureLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Warning);
            logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        });

        builder.ConfigureServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>("McpBearer", options =>
            {
                options.Authority = null;
                options.RequireHttpsMetadata = false;
                options.ConfigurationManager = issuer.Configuration();
            });

            // Browser sign-in is not part of the eval host; keep the OIDC handler from fetching Entra's metadata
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
        });
    }

    // The factory looks for the API next to the solution's root, but the API lives under src/api
    private static string ApiContentRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Menlo.slnx")))
        {
            directory = directory.Parent;
        }

        return directory is null
            ? throw new InvalidOperationException("Run the eval host from a checkout of Menlo: Menlo.slnx was not found above the build output.")
            : Path.Combine(directory.FullName, "src", "api", "Menlo.Api");
    }

    /// <summary>Stores the member the token names, and a second one, as if they had signed in to Menlo in the browser.</summary>
    public async Task AddMemberAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = Services.CreateScope();
        TimeProvider time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        IUserContext users = scope.ServiceProvider.GetRequiredService<IUserContext>();
        // A second member who has signed in, so the skills can be tried with a payer split between two people
        (string Oid, string Email, string Name)[] members =
        [
            (EvalTokenIssuer.MemberOid, "eval-member@example.com", "Eval Member"),
            ("00000000-0000-4000-8000-0000000000bb", "eval-partner@example.com", "Eval Partner"),
        ];
        foreach ((string oid, string email, string name) in members)
        {
            users.Users.Add(User.Create(new ExternalUserId(oid), email, name, time.GetUtcNow()).Value);
        }
        await users.SaveChangesAsync(cancellationToken);
    }
}
