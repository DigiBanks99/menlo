using Menlo.Api.Tests.Fixtures;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Net;
using System.Web;

namespace Menlo.Api.Tests.Auth;

/// <summary>
/// Tests for LoginEndpoint.
/// </summary>
public sealed class LoginEndpointTests : TestFixture, IDisposable
{
    private readonly TestWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LoginEndpointTests()
    {
        _factory = new TestWebApplicationFactory();
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Test]
    public async Task GivenNoReturnUrl_WhenInitiatingLogin()
    {
        HttpResponseMessage response = await _client.GetAsync("/auth/login", TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
        ItShouldChallengeTheOidcProvider(response);
    }

    [Test]
    public async Task GivenValidRelativeReturnUrl_WhenInitiatingLogin()
    {
        HttpResponseMessage response = await _client.GetAsync("/auth/login?returnUrl=/dashboard", TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    public async Task GivenEmptyReturnUrl_WhenInitiatingLogin()
    {
        HttpResponseMessage response = await _client.GetAsync("/auth/login?returnUrl=", TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    public async Task GivenAbsoluteReturnUrl_WhenInitiatingLogin()
    {
        HttpResponseMessage response = await _client.GetAsync("/auth/login?returnUrl=https://evil.com", TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    public async Task GivenProtocolRelativeUrl_WhenInitiatingLogin()
    {
        HttpResponseMessage response = await _client.GetAsync("/auth/login?returnUrl=//evil.com", TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    public async Task GivenValidNestedPath_WhenInitiatingLogin()
    {
        HttpResponseMessage response = await _client.GetAsync("/auth/login?returnUrl=/budget/2024/january", TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldHaveLocationHeader(response);
    }

    [Test]
    [Arguments("//evil.example", "/")]
    [Arguments("https://evil.example", "/")]
    [Arguments("/\\evil.example", "/")]
    [Arguments("home", "/")]
    [Arguments("/budgets?x=1", "/budgets?x=1")]
    public async Task GivenReturnUrl_WhenInitiatingLogin_ThenOnlyALocalOneIsKept(string returnUrl, string expected)
    {
        HttpResponseMessage response = await _client.GetAsync(
            $"/auth/login?returnUrl={Uri.EscapeDataString(returnUrl)}",
            TestContext.Current!.Execution.CancellationToken);

        ItShouldRedirect(response);
        ItShouldReturnTo(response, expected);
    }

    // Assertion Helpers
    private void ItShouldReturnTo(HttpResponseMessage response, string expected)
    {
        // The return address travels in the protected OIDC state, which the app's own data format can open
        OpenIdConnectOptions options = _factory.Services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        string state = HttpUtility.ParseQueryString(response.Headers.Location!.Query)["state"]!;

        options.StateDataFormat.Unprotect(state)!.RedirectUri.ShouldBe(expected);
    }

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

    private static void ItShouldChallengeTheOidcProvider(HttpResponseMessage response)
    {
        response.Headers.Location.ShouldNotBeNull();
        response.Headers.Location.AbsoluteUri.ShouldStartWith("https://login.test/authorize");
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
