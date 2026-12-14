using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>The skip-to-content link in a real browser: the first Tab reaches it and Enter moves focus to the page content.</summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class SkipLinkBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    public async Task GivenSomeoneSignedIn_WhenTabbingFromAFreshPage()
    {
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory());
        IPage page = app.Page;
        ILocator skip = page.GetByTestId("mnl-skip-link");

        await page.GotoAsync("/");
        await page.Keyboard.PressAsync("Tab");
        await ItShouldFocusTheSkipLinkAndShowIt();

        await page.Keyboard.PressAsync("Enter");
        await ItShouldMoveFocusToTheMainContent();

        ItShouldHaveBrokenNoRule();

        async Task ItShouldFocusTheSkipLinkAndShowIt()
        {
            await Expect(skip).ToBeFocusedAsync();
            await Expect(skip).ToBeInViewportAsync();
        }

        async Task ItShouldMoveFocusToTheMainContent() => await Expect(page.Locator("main#main")).ToBeFocusedAsync();

        void ItShouldHaveBrokenNoRule()
        {
            app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
            app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
        }
    }
}
