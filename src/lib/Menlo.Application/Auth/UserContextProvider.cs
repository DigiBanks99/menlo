using CSharpFunctionalExtensions;
using Menlo.Lib.Auth.Abstractions;
using Menlo.Lib.Auth.Errors;
using Menlo.Lib.Auth.Models;
using Menlo.Lib.Auth.ValueObjects;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Menlo.Application.Auth;

/// <summary>
/// Resolves the current authenticated user's identity into a lightweight <see cref="UserContext"/> projection. The user is
/// found by the Entra object ID, from the configured tenant (see <see cref="EntraIdentity"/>).
/// </summary>
public sealed class UserContextProvider(IHttpContextAccessor httpContextAccessor, IUserContext userContext, EntraTenant tenant)
    : IUserContextProvider
{
    public async Task<Result<UserContext, AuthError>> GetUserContextAsync(CancellationToken cancellationToken = default)
    {
        ClaimsPrincipal? principal = httpContextAccessor.HttpContext?.User;

        if (principal is null)
        {
            return new UnauthenticatedError();
        }

        string? externalIdValue = EntraIdentity.FindObjectId(principal, tenant.Id);
        if (externalIdValue is null)
        {
            return new UnauthenticatedError();
        }

        ExternalUserId externalId = new(externalIdValue);

        Lib.Auth.Entities.User? user = await userContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.ExternalId == externalId, cancellationToken);

        if (user is null)
        {
            return new UserNotFoundError(externalIdValue);
        }

        return new UserContext(user.Id);
    }
}
