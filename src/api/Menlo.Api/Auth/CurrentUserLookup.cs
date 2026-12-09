using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Menlo.Api.Auth;

internal static class CurrentUserLookup
{
    /// <summary>The principal's Entra object ID, when it comes from the configured tenant; otherwise <c>null</c>.</summary>
    public static string? FindExternalId(ClaimsPrincipal principal, EntraTenant tenant) =>
        EntraIdentity.FindObjectId(principal, tenant.Id);

    public static Task<User?> FindUserAsync(
        ClaimsPrincipal principal,
        IUserContext userContext,
        EntraTenant tenant,
        CancellationToken cancellationToken = default) =>
        FindUserAsync(principal, userContext.Users, tenant, cancellationToken);

    public static async Task<User?> FindUserAsync(
        ClaimsPrincipal principal,
        IQueryable<User> users,
        EntraTenant tenant,
        CancellationToken cancellationToken = default)
    {
        string? externalId = FindExternalId(principal, tenant);
        if (externalId is null)
        {
            return null;
        }

        ExternalUserId normalizedExternalId = new(externalId);
        return await users.FirstOrDefaultAsync(user => user.ExternalId == normalizedExternalId, cancellationToken);
    }
}
