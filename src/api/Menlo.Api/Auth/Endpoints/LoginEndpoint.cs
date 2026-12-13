using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace Menlo.Api.Auth.Endpoints;

/// <summary>
/// Handles the OIDC login flow.
/// </summary>
public static class LoginEndpoint
{
    extension(RouteGroupBuilder group)
    {
        /// <summary>
        /// Maps the login endpoint.
        /// </summary>
        /// <param name="group">The route group builder.</param>
        public RouteGroupBuilder MapLogin()
        {
            group.MapGet("/login", Handle)
                .WithName("Login")
                .WithSummary("Initiates OIDC login flow")
                .AllowAnonymous();

            return group;
        }
    }

    private static IResult Handle(HttpContext context, string? returnUrl = "/")
    {
        // Prevent open redirect attacks - only allow local URLs
        AuthenticationProperties properties = new()
        {
            RedirectUri = LocalUrl.OrRoot(returnUrl)
        };

        return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
    }
}


