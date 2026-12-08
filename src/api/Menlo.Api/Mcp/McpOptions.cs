using Microsoft.Extensions.Options;

namespace Menlo.Api.Mcp;

/// <summary>
/// Settings for the MCP endpoint that claude.ai connects to. The endpoint is only mapped while <see cref="FeatureFlag"/> is on.
/// </summary>
public sealed class McpOptions
{
    /// <summary>The configuration section the options bind to.</summary>
    public const string SectionName = "Mcp";

    /// <summary>The configuration key of the flag that switches the endpoint on.</summary>
    public const string FeatureFlag = "Features:Mcp";

    /// <summary>
    /// The audience of an access token for Menlo's API: the client ID of Menlo's Entra app registration. Falls back to
    /// <c>AzureAd:ClientId</c> when it isn't set.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>The delegated scope a token must carry in <c>scp</c>, without the <c>api://</c> prefix.</summary>
    public string Scope { get; set; } = "mcp.access";
}

internal sealed class McpOptionsValidator : IValidateOptions<McpOptions>
{
    public ValidateOptionsResult Validate(string? name, McpOptions options)
    {
        List<string> failures = [];

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Audience is required (Mcp:Audience, or AzureAd:ClientId).");
        }

        if (string.IsNullOrWhiteSpace(options.Scope))
        {
            failures.Add("Scope is required.");
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}

internal static class McpDefaults
{
    /// <summary>The JWT bearer scheme that only <c>/mcp</c> uses.</summary>
    public const string BearerScheme = "McpBearer";

    /// <summary>The policy that guards <c>/mcp</c>.</summary>
    public const string AccessPolicy = "McpAccess";

    public const string McpPath = "/mcp";

    public const string ProtectedResourceMetadataPath = "/.well-known/oauth-protected-resource";

    /// <summary>Code of the problem details returned when the token's <c>oid</c> matches no <c>User</c>.</summary>
    public const string UserNotFoundCode = "Auth.McpUserNotFound";

    /// <summary>The HttpContext item that holds the matched <c>User</c> for the tools.</summary>
    public const string CallerItemKey = "Menlo.Mcp.Caller";
}
