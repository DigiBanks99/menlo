namespace Menlo.Api.Mcp;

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
