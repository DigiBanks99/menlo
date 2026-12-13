using Menlo.Api.Auth.Policies;
using Menlo.Application.Auth;
using Menlo.Lib.Auth.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using System.Security.Claims;

namespace Menlo.Api.Auth.Endpoints;

/// <summary>
/// Returns the current user's profile.
/// </summary>
public static class GetUserEndpoint
{
    extension(RouteGroupBuilder group)
    {
        /// <summary>
        /// Maps the user endpoint.
        /// </summary>
        /// <param name="group">The route group builder.</param>
        public RouteGroupBuilder MapGetUser()
        {
            group.MapGet("/user", Handle)
                .WithName("GetCurrentUser")
                .WithSummary("Returns the current user's profile and roles")
                .RequireAuthorization(MenloPolicies.RequireAuthenticated)
                .Produces<UserProfile>(StatusCodes.Status200OK)
                .Produces(StatusCodes.Status401Unauthorized);
            return group;
        }
    }

    private static async Task<IResult> Handle(
        ClaimsPrincipal user,
        [FromServices] IServiceProvider serviceProvider,
        [FromServices] EntraTenant tenant,
        CancellationToken cancellationToken)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return Results.Unauthorized();
        }

        Menlo.Lib.Auth.Entities.User? currentUser = null;

        try
        {
            IUserContext userContext = serviceProvider.GetRequiredService<IUserContext>();

            currentUser = await CurrentUserLookup.FindUserAsync(
                user,
                userContext.Users.AsNoTracking(),
                tenant,
                cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DbException)
        {
            currentUser = null;
        }

        string[] roles = [.. user.FindAll(ClaimTypes.Role).Select(claim => claim.Value)];
        string defaultEmail = user.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        string defaultDisplayName = user.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        string defaultId = CurrentUserLookup.FindExternalId(user, tenant) ?? string.Empty;

        UserProfile profile = new(
            Id: currentUser?.Id.Value.ToString() ?? defaultId,
            Email: currentUser?.Email ?? defaultEmail,
            DisplayName: currentUser?.DisplayName ?? defaultDisplayName,
            Roles: roles);

        return Results.Ok(profile);
    }
}


