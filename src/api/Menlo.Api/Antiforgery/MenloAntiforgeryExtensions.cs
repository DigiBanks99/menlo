using Menlo.Api.Ui.Shared;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Menlo.Api.Antiforgery;

internal static class MenloAntiforgeryExtensions
{
    extension(IHostApplicationBuilder builder)
    {
        public IHostApplicationBuilder AddMenloAntiforgery()
        {
            builder.Services.AddAntiforgery(options =>
            {
                options.Cookie.Name = MenloAntiforgeryDefaults.CookieTokenName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.IsEssential = true;
                options.HeaderName = MenloAntiforgeryDefaults.HeaderName;
            });

            return builder;
        }
    }

    extension(WebApplication app)
    {
        public WebApplication UseMenloAntiforgery()
        {
            app.Use(async (context, next) =>
            {
                if (context.Request.IsHttps && ShouldEmitRequestToken(context.Request))
                {
                    IAntiforgery antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                    AntiforgeryTokenSet tokens = antiforgery.GetAndStoreTokens(context);

                    if (!string.IsNullOrWhiteSpace(tokens.RequestToken))
                    {
                        context.Response.Cookies.Append(
                            MenloAntiforgeryDefaults.RequestTokenCookieName,
                            tokens.RequestToken,
                            BuildRequestTokenCookieOptions());
                    }
                }

                if (context.Request.IsHttps && RequiresValidation(context))
                {
                    IAntiforgery antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();

                    try
                    {
                        await antiforgery.ValidateRequestAsync(context);
                    }
                    catch (AntiforgeryValidationException)
                    {
                        context.Response.StatusCode = StatusCodes.Status400BadRequest;

                        IProblemDetailsService problemDetailsService =
                            context.RequestServices.GetRequiredService<IProblemDetailsService>();

                        await problemDetailsService.WriteAsync(new ProblemDetailsContext
                        {
                            HttpContext = context,
                            ProblemDetails = new ProblemDetails
                            {
                                Status = StatusCodes.Status400BadRequest,
                                Title = "Invalid anti-forgery token.",
                                Detail = $"Send the {MenloAntiforgeryDefaults.HeaderName} header with the request token cookie."
                            }
                        });

                        return;
                    }
                }

                await next(context);
            });

            return app;
        }
    }

    // JSON API calls and UI form posts both change data on behalf of the signed-in person
    private static bool RequiresValidation(HttpContext context) =>
        (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || UiEndpointMetadata.IsOn(context))
        && (HttpMethods.IsPost(context.Request.Method)
            || HttpMethods.IsPut(context.Request.Method)
            || HttpMethods.IsPatch(context.Request.Method)
            || HttpMethods.IsDelete(context.Request.Method));

    private static bool ShouldEmitRequestToken(HttpRequest request)
    {
        // /mcp takes a bearer token, which a browser never sends by itself, so it has no cross-site risk to guard
        if (request.Path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/.well-known", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!(HttpMethods.IsGet(request.Method)
            || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method)
            || HttpMethods.IsTrace(request.Method)))
        {
            return false;
        }

        return request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || request.Headers.Accept.Any(accept => accept?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true)
            || !Path.HasExtension(request.Path.Value);
    }

    private static CookieOptions BuildRequestTokenCookieOptions() => new()
    {
        HttpOnly = false,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        IsEssential = true
    };
}

internal static class MenloAntiforgeryDefaults
{
    public const string CookieTokenName = ".Menlo.Antiforgery";
    public const string RequestTokenCookieName = "XSRF-TOKEN";
    public const string HeaderName = "X-XSRF-TOKEN";
}
