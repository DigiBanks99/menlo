using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Menlo.Api.Mcp;

internal static class McpUserLookup
{
    /// <summary>
    /// Finds the <c>User</c> whose external id is the token's Entra object ID. <c>sub</c> is different in every app
    /// registration, so the connector's token never matches on it; <c>oid</c> is the same across the tenant.
    /// </summary>
    public static async Task<User?> FindUserAsync(
        ClaimsPrincipal principal,
        IQueryable<User> users,
        CancellationToken cancellationToken)
    {
        string? oid = principal.FindFirstValue("oid");
        if (string.IsNullOrWhiteSpace(oid))
        {
            return null;
        }

        ExternalUserId externalId = new(oid);
        return await users.AsNoTracking().FirstOrDefaultAsync(user => user.ExternalId == externalId, cancellationToken);
    }
}
