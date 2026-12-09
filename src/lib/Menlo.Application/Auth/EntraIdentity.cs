using System.Security.Claims;

namespace Menlo.Application.Auth;

/// <summary>The Entra ID tenant Menlo signs people in from (<c>AzureAd:TenantId</c>).</summary>
public sealed record EntraTenant(string Id);

/// <summary>
/// Reads who a principal is from its Entra ID claims. A person is their object ID (<c>oid</c>), which is the same in every
/// app registration of the tenant, and the token must come from the configured tenant. <c>sub</c> is different in every
/// app registration, and <c>appid</c> and <c>azp</c> name an application, so none of them identify a person.
/// </summary>
public static class EntraIdentity
{
    private const string ObjectIdentifierUri = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    private const string TenantIdentifierUri = "http://schemas.microsoft.com/identity/claims/tenantid";

    /// <summary>
    /// The object ID, read under its short name (a bearer token) or its mapped name (cookie and OIDC sign-in), or
    /// <c>null</c> when it is missing or the token's <c>tid</c> isn't <paramref name="tenantId"/>.
    /// </summary>
    public static string? FindObjectId(ClaimsPrincipal principal, string tenantId)
    {
        string? tid = Find(principal, "tid", TenantIdentifierUri);
        if (string.IsNullOrWhiteSpace(tenantId)
            || !string.Equals(tid, tenantId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Find(principal, "oid", ObjectIdentifierUri);
    }

    /// <summary>
    /// The token's <c>sub</c>, read under its short or mapped name. Only the one-time move of a user keyed by <c>sub</c>
    /// to <c>oid</c> uses it.
    /// </summary>
    public static string? FindSubject(ClaimsPrincipal principal) => Find(principal, "sub", ClaimTypes.NameIdentifier);

    private static string? Find(ClaimsPrincipal principal, string shortName, string mappedName)
    {
        string? value = principal.FindFirstValue(shortName);
        if (string.IsNullOrWhiteSpace(value))
        {
            value = principal.FindFirstValue(mappedName);
        }

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
