using Menlo.Api.Auth;
using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;

namespace Menlo.Api.Mcp;

/// <summary>
/// The MCP endpoint that claude.ai connects to. A member adds <c>/mcp</c> as a custom connector and signs in with Microsoft;
/// Entra ID is the authorization server and Menlo only validates the access token it issues.
/// </summary>
public static class McpExtensions
{
    extension(IHostApplicationBuilder builder)
    {
        /// <summary>
        /// Registers the MCP server, the <c>McpBearer</c> scheme and the <c>McpAccess</c> policy. Does nothing while
        /// <c>Features:Mcp</c> is off, so a deployment without the connector needs none of its settings.
        /// </summary>
        public IHostApplicationBuilder AddMenloMcp()
        {
            if (!builder.Configuration.GetValue(McpOptions.FeatureFlag, defaultValue: false))
            {
                return builder;
            }

            builder.Services
                .AddOptions<McpOptions>()
                .BindConfiguration(McpOptions.SectionName)
                .PostConfigure<IConfiguration>((options, configuration) =>
                    options.Audience = string.IsNullOrWhiteSpace(options.Audience) ? configuration["AzureAd:ClientId"] : options.Audience)
                .ValidateOnStart();
            builder.Services.AddSingleton<IValidateOptions<McpOptions>, McpOptionsValidator>();

            builder.Services
                .AddAuthentication()
                .AddJwtBearer(McpDefaults.BearerScheme, _ => { });
            builder.Services
                .AddOptions<JwtBearerOptions>(McpDefaults.BearerScheme)
                .Configure<IOptions<McpOptions>, IConfiguration>(ConfigureBearer);

            builder.Services
                .AddAuthorizationBuilder()
                .AddPolicy(McpDefaults.AccessPolicy, policy => policy
                    .AddAuthenticationSchemes(McpDefaults.BearerScheme)
                    .RequireAuthenticatedUser()
                    .AddRequirements(new McpAccessRequirement()));
            builder.Services.AddSingleton<IAuthorizationHandler, McpAccessHandler>();

            // Stateless: one API instance, and every tool is one request and one response
            builder.Services
                .AddMcpServer()
                .WithHttpTransport(options => options.Stateless = true)
                .WithTools<MenloTools>()
                .WithTools<BudgetTools>()
                .WithTools<BudgetListTools>()
                .WithTools<BudgetProposalTools>()
                .WithTools<HomeLoanTools>()
                .WithTools<PurchaseTools>();
            builder.Services.AddScoped<BudgetImport>();
            builder.Services.AddScoped<ToolList>();
            builder.Services.AddScoped<BudgetTotals>();

            return builder;
        }
    }

    extension(WebApplication app)
    {
        /// <summary>
        /// Maps <c>/mcp</c> and the protected-resource metadata. Unmapped while <c>Features:Mcp</c> is off, so both answer 404.
        /// </summary>
        public WebApplication MapMenloMcp()
        {
            if (!app.Configuration.GetValue(McpOptions.FeatureFlag, defaultValue: false))
            {
                // The UI's fallback would answer a POST to an unmapped /mcp with 405, so say 404 outright
                app.Map(McpDefaults.McpPath, () => Results.NotFound()).ExcludeFromDescription();
                return app;
            }

            app.MapGet(McpDefaults.ProtectedResourceMetadataPath, ProtectedResourceMetadata)
                .WithName("GetMcpProtectedResource")
                .ExcludeFromDescription()
                .AllowAnonymous();

            app.MapMcp(McpDefaults.McpPath).RequireAuthorization(McpDefaults.AccessPolicy);
            return app;
        }
    }

    extension(IApplicationBuilder app)
    {
        /// <summary>
        /// Finds the member behind a valid MCP token before the transport runs. A token whose <c>oid</c> matches no
        /// <c>User</c> is refused with 403: a member must sign in to Menlo in the browser first, and the connector never
        /// creates a <c>User</c>. Call it after <c>UseAuthorization()</c>.
        /// </summary>
        public IApplicationBuilder UseMenloMcpCaller() =>
            app.UseWhen(
                context => context.Request.Path.StartsWithSegments(McpDefaults.McpPath, StringComparison.OrdinalIgnoreCase)
                    && context.User.Identity?.IsAuthenticated == true,
                branch => branch.Use(FindCallerAsync));
    }

    private static async Task FindCallerAsync(HttpContext context, RequestDelegate next)
    {
        // Look the member up in a scope of its own: the request's DbContext builds the stamp factories when it is first
        // resolved, and they must be built after CurrentUser is set below
        User? user;
        await using (AsyncServiceScope lookup = context.RequestServices.CreateAsyncScope())
        {
            user = await McpUserLookup.FindUserAsync(
                context.User,
                lookup.ServiceProvider.GetRequiredService<IUserContext>().Users,
                context.RequestServices.GetRequiredService<EntraTenant>(),
                context.RequestAborted);
        }

        if (user is null)
        {
            await Results.Problem(
                    title: "Sign in to Menlo in the browser first.",
                    detail: "Your Microsoft account has no Menlo user. Sign in to Menlo in the browser, then connect Claude again.",
                    statusCode: StatusCodes.Status403Forbidden,
                    extensions: new Dictionary<string, object?> { ["code"] = McpDefaults.UserNotFoundCode })
                .ExecuteAsync(context);
            return;
        }

        context.Items[McpDefaults.CallerItemKey] = user;
        // The stamp factories read this when the DbContext is built, so a change is recorded as the member, not the system user
        context.RequestServices.GetRequiredService<CurrentUser>().Set(new UserContext(user.Id));
        await next(context);
    }

    private static void ConfigureBearer(JwtBearerOptions options, IOptions<McpOptions> mcp, IConfiguration configuration)
    {
        string instance = configuration["AzureAd:Instance"] is { Length: > 0 } configured
            ? configured
            : "https://login.microsoftonline.com/";
        string audience = mcp.Value.Audience!;

        options.Authority = $"{instance.TrimEnd('/')}/{configuration["AzureAd:TenantId"]}/v2.0";
        // Keep the claim names the token carries (oid, scp, tid) instead of the legacy WS-Federation URIs
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidAudiences = [audience, $"api://{audience}"],
            ValidateLifetime = true,
            NameClaimType = "name",
            RoleClaimType = "roles"
        };

        options.Events = new JwtBearerEvents
        {
            OnChallenge = context =>
            {
                // Point the client at the protected-resource metadata, so it can find Entra ID
                HttpRequest request = context.Request;
                string metadata = $"{request.Scheme}://{request.Host}{McpDefaults.ProtectedResourceMetadataPath}";
                string error = context.AuthenticateFailure is null ? string.Empty : "error=\"invalid_token\", ";
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = $"Bearer {error}resource_metadata=\"{metadata}\"";
                context.HandleResponse();
                return Task.CompletedTask;
            }
        };
    }

    private static IResult ProtectedResourceMetadata(
        HttpContext context,
        [FromServices] IOptions<McpOptions> mcp,
        [FromServices] IConfiguration configuration)
    {
        string origin = $"{context.Request.Scheme}://{context.Request.Host}";
        string instance = configuration["AzureAd:Instance"] is { Length: > 0 } configured
            ? configured
            : "https://login.microsoftonline.com/";

        return Results.Json(new ProtectedResource(
            Resource: $"{origin}{McpDefaults.McpPath}",
            AuthorizationServers: [$"{instance.TrimEnd('/')}/{configuration["AzureAd:TenantId"]}/v2.0"],
            ScopesSupported: [$"api://{mcp.Value.Audience}/{mcp.Value.Scope}"],
            BearerMethodsSupported: ["header"]));
    }
}

/// <summary>RFC 9728 protected-resource metadata.</summary>
internal sealed record ProtectedResource(
    [property: System.Text.Json.Serialization.JsonPropertyName("resource")] string Resource,
    [property: System.Text.Json.Serialization.JsonPropertyName("authorization_servers")] string[] AuthorizationServers,
    [property: System.Text.Json.Serialization.JsonPropertyName("scopes_supported")] string[] ScopesSupported,
    [property: System.Text.Json.Serialization.JsonPropertyName("bearer_methods_supported")] string[] BearerMethodsSupported);

/// <summary>The token must come from Menlo's tenant and carry the <c>mcp.access</c> scope.</summary>
internal sealed class McpAccessRequirement : IAuthorizationRequirement;

internal sealed class McpAccessHandler(IOptions<McpOptions> mcp, IConfiguration configuration)
    : AuthorizationHandler<McpAccessRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, McpAccessRequirement requirement)
    {
        ClaimsPrincipal user = context.User;

        bool rightTenant = string.Equals(
            user.FindFirstValue("tid"),
            configuration["AzureAd:TenantId"],
            StringComparison.OrdinalIgnoreCase);

        // An app-only token has roles and no scp: it is no member's delegation
        string[] scopes = user.FindFirstValue("scp")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        bool hasScope = scopes.Contains(mcp.Value.Scope, StringComparer.Ordinal);

        if (rightTenant && hasScope)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
