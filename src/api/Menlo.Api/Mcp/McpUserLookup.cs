using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Menlo.Api.Mcp;

internal static class McpUserLookup
{
    /// <summary>
    /// Finds the <c>User</c> whose external id is the token's Entra object ID, when the token is from the configured
    /// tenant. <c>sub</c> is different in every app registration, so the connector's token never matches on it; <c>oid</c>
    /// is the same across the tenant. It never moves or creates a user.
    /// </summary>
    public static async Task<User?> FindUserAsync(
        ClaimsPrincipal principal,
        IQueryable<User> users,
        EntraTenant tenant,
        CancellationToken cancellationToken)
    {
        string? oid = EntraIdentity.FindObjectId(principal, tenant.Id);
        if (oid is null)
        {
            return null;
        }

        ExternalUserId externalId = new(oid);
        return await users.AsNoTracking().FirstOrDefaultAsync(user => user.ExternalId == externalId, cancellationToken);
    }
}
