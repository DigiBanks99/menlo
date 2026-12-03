using Menlo.Api.Tests.Fixtures;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using TUnit.Core.Interfaces;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// One browser for the whole test session. Each test gets its own <see cref="AppSession"/>: the app
/// on a real port with a real database, and a fresh browser context pointed at it.
/// </summary>
/// <remarks>
/// The tests drive the installed Chrome, so there is no browser to download. Set
/// <c>MENLO_E2E_BROWSER_CHANNEL</c> to another channel (such as <c>msedge</c>), or to <c>bundled</c>
/// to use the Chromium that <c>playwright install chromium</c> downloads.
/// </remarks>
public sealed class BrowserFixture : IAsyncInitializer, IAsyncDisposable
{
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async Task InitializeAsync()
    {
        string channel = Environment.GetEnvironmentVariable("MENLO_E2E_BROWSER_CHANNEL") is { Length: > 0 } value ? value : "chrome";

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Channel = channel == "bundled" ? null : channel,
            Headless = Environment.GetEnvironmentVariable("MENLO_E2E_HEADED") != "1"
        });
    }

    /// <summary>
    /// Starts the app on a free port and opens a page on it, signed in as the test user.
    /// </summary>
    public async Task<AppSession> StartAsync(
        PostgresTestWebApplicationFactory factory,
        ViewportSize? viewport = null,
        ColorScheme colorScheme = ColorScheme.Light)
    {
        factory.UseKestrel(0);
        factory.StartServer();

        string address = factory.Services
            .GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.First()
            .Replace("127.0.0.1", "localhost", StringComparison.Ordinal)
            .Replace("[::1]", "localhost", StringComparison.Ordinal);

        IBrowserContext context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = address,
            ViewportSize = viewport ?? new ViewportSize { Width = 1280, Height = 900 },
            ColorScheme = colorScheme,
            // The test host listens on plain HTTP. This header, which the app trusts from loopback, makes it treat
            // requests as HTTPS, so the anti-forgery tokens and Secure cookies behave as they do in production.
            ExtraHTTPHeaders = new Dictionary<string, string> { ["X-Forwarded-Proto"] = "https" }
        });

        context.SetDefaultTimeout(10_000);
        AppSession session = new(factory, context);
        await context.ExposeFunctionAsync<string>(AppSession.CspViolationBinding, session.CspViolations.Add);
        await context.AddInitScriptAsync(AppSession.InitScript);
        await session.OpenPageAsync();

        return session;
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }
}

/// <summary>
/// The running app and a browser page on it. It records every Content Security Policy violation and every other
/// error the browser logged, so a test can assert that a flow broke no rule, and it can wait for htmx to finish.
/// </summary>
public sealed class AppSession : IAsyncDisposable
{
    internal const string CspViolationBinding = "__menloCspViolation";

    /// <summary>
    /// Runs in every document before the app's scripts. Playwright injects it, so the page's own Content Security
    /// Policy doesn't block it. It reports <c>securitypolicyviolation</c> events, and counts the XHRs in flight
    /// (htmx sends every request with XHR) for <see cref="HtmxIdleAsync"/>.
    /// </summary>
    internal const string InitScript =
        """
        (() => {
          document.addEventListener('securitypolicyviolation', e =>
            window.__menloCspViolation(`${e.effectiveDirective} blocked ${e.blockedURI || 'inline'} at ${e.sourceFile}:${e.lineNumber}`));

          window.__menloXhrInFlight = 0;
          const send = XMLHttpRequest.prototype.send;
          XMLHttpRequest.prototype.send = function (...args) {
            window.__menloXhrInFlight++;
            this.addEventListener('loadend', () => window.__menloXhrInFlight--, { once: true });
            return send.apply(this, args);
          };
        })();
        """;

    /// <summary>
    /// True when no XHR is in flight and htmx is neither swapping nor settling. htmx handles a response in the XHR's
    /// <c>load</c> handler, which runs before <c>loadend</c>, so a request counts as in flight until it is swapped in.
    /// </summary>
    private const string HtmxIsIdle =
        "() => window.__menloXhrInFlight === 0 && !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')";

    /// <summary>
    /// The console errors htmx logs when a request is aborted. <c>hx-sync="…:replace"</c> aborts a request on
    /// purpose, so these are the app working. A network error still shows as <c>htmx:sendError</c>.
    /// </summary>
    private static readonly HashSet<string> HtmxAbortErrors = ["htmx:afterRequest", "htmx:sendAbort"];

    private readonly PostgresTestWebApplicationFactory _factory;
    private readonly IBrowserContext _context;

    internal AppSession(PostgresTestWebApplicationFactory factory, IBrowserContext context)
    {
        _factory = factory;
        _context = context;
    }

    /// <summary>The page.</summary>
    public IPage Page { get; private set; } = null!;

    /// <summary>The app's services, for setting up data a test needs before it opens a page.</summary>
    public IServiceProvider Services => _factory.Services;

    /// <summary>Content Security Policy violations the page reported (<c>securitypolicyviolation</c> events).</summary>
    public List<string> CspViolations { get; } = [];

    /// <summary>
    /// Console errors and uncaught exceptions, apart from a 422 response and htmx's messages for an aborted request.
    /// Chrome also logs a Content Security Policy violation here.
    /// </summary>
    public List<string> BrowserErrors { get; } = [];

    /// <summary>
    /// Waits until htmx has sent, swapped and settled every request. Call it after an action that starts a request
    /// the next step depends on: Playwright waits for elements, not for htmx, and <c>LoadState.NetworkIdle</c> only
    /// covers page loads.
    /// </summary>
    public async Task HtmxIdleAsync() => await Page.WaitForFunctionAsync(HtmxIsIdle);

    internal async Task OpenPageAsync()
    {
        Page = await _context.NewPageAsync();
        Page.Console += (_, message) =>
        {
            // Chrome logs every 4xx response as an error. A 422 is the app working: a form sent back with its errors.
            if (message.Type == "error"
                && !message.Text.Contains("status of 422", StringComparison.Ordinal)
                && !HtmxAbortErrors.Contains(message.Text))
            {
                BrowserErrors.Add(message.Text);
            }
        };
        Page.PageError += (_, error) => BrowserErrors.Add(error);
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        await _factory.DisposeAsync();
    }
}
