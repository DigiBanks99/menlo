using Menlo.Api.Tests.Fixtures;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net;
using System.Web;

namespace Menlo.Api.Tests.Auth;

/// <summary>
/// Tests for LogoutEndpoint.
/// </summary>
public sealed class LogoutEndpointTests : TestFixture, IDisposable
{
    private readonly TestWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LogoutEndpointTests()
    {
        _factory = new TestWebApplicationFactory();
        _client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Test]
    public async Task GivenAuthenticatedUser_WhenLoggingOut()
    {
        HttpResponseMessage response = await _client.PostAsync("/auth/logout", null, TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    public async Task GivenAuthenticatedUser_WhenLoggingOutWithReturnUrl()
    {
        HttpResponseMessage response = await _client.PostAsync("/auth/logout?returnUrl=/home", null, TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    public async Task GivenAuthenticatedUser_WhenLoggingOutWithEmptyReturnUrl()
    {
        HttpResponseMessage response = await _client.PostAsync("/auth/logout?returnUrl=", null, TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    public async Task GivenUnauthenticatedUser_WhenAttemptingLogout()
    {
        using TestWebApplicationFactory unauthenticatedFactory = new()
        {
            SimulateUnauthenticated = true
        };
        using HttpClient unauthenticatedClient = unauthenticatedFactory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        HttpResponseMessage response = await unauthenticatedClient.PostAsync("/auth/logout", null, TestContext.Current!.Execution.CancellationToken);

        ItShouldHaveBeenUnauthorised(response);
    }

    [Test]
    [Arguments("//evil.example", "/")]
    [Arguments("https://evil.example", "/")]
    [Arguments("/\\evil.example", "/")]
    [Arguments("home", "/")]
    [Arguments("/budgets?x=1", "/budgets?x=1")]
    public async Task GivenReturnUrl_WhenLoggingOut_ThenOnlyALocalOneIsKept(string returnUrl, string expected)
    {
        HttpResponseMessage response = await _client.PostAsync(
            $"/auth/logout?returnUrl={Uri.EscapeDataString(returnUrl)}",
            null,
            TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);

        // The return address travels in the protected OIDC state, which the app's own data format can open
        OpenIdConnectOptions options = _factory.Services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        string state = HttpUtility.ParseQueryString(response.Headers.Location!.Query)["state"]!;
        options.StateDataFormat.Unprotect(state)!.RedirectUri.ShouldBe(expected);
    }

    // Assertion Helpers
    private static void ItShouldRedirect(HttpResponseMessage response)
    {
        (response.StatusCode == HttpStatusCode.Found ||
         response.StatusCode == HttpStatusCode.Redirect ||
         response.StatusCode == HttpStatusCode.SeeOther ||
         response.StatusCode == HttpStatusCode.TemporaryRedirect).ShouldBeTrue();
    }

    private static void ItShouldHaveLocationHeader(HttpResponseMessage response)
    {
        response.Headers.Location.ShouldNotBeNull();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}


