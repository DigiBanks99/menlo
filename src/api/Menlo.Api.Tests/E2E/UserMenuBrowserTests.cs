using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The menu on the avatar in a real browser: opening it, moving through it and closing it with the keyboard, and
/// signing out from it.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class UserMenuBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    public async Task GivenSomeoneSignedIn_WhenUsingTheAvatarMenuWithTheKeyboard()
    {
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory());
        IPage page = app.Page;
        ILocator trigger = page.GetByTestId("mnl-user-menu").GetByTestId("mnl-menu-trigger");
        ILocator panel = page.GetByTestId("mnl-user-menu").GetByTestId("mnl-menu-panel");

        await page.GotoAsync("/");
        await ItShouldKeepTheMenuClosedAtFirst();

        await trigger.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await ItShouldOpenTheMenuShowingWhoIsSignedIn();

        await page.Keyboard.PressAsync("Tab");
        await ItShouldMoveFocusToSignOut();

        await page.Keyboard.PressAsync("Escape");
        await ItShouldCloseTheMenuAndReturnFocusToTheTrigger();

        await page.Keyboard.PressAsync("Space");
        await Expect(panel).ToBeVisibleAsync();

        await page.Mouse.ClickAsync(5, 600);
        await Expect(panel).ToBeHiddenAsync();

        ItShouldHaveBrokenNoRule();

        async Task ItShouldKeepTheMenuClosedAtFirst()
        {
            await Expect(trigger).ToBeVisibleAsync();
            await Expect(panel).ToBeHiddenAsync();
            await Expect(trigger).ToHaveAttributeAsync("aria-label", "Account menu for Test User");
        }

        async Task ItShouldOpenTheMenuShowingWhoIsSignedIn()
        {
            await Expect(panel).ToBeVisibleAsync();
            await Expect(panel.GetByTestId("mnl-user-name")).ToHaveTextAsync(TestAuthHandler.DefaultName);
        }

        async Task ItShouldMoveFocusToSignOut() => await Expect(page.GetByTestId("sign-out-button")).ToBeFocusedAsync();

        async Task ItShouldCloseTheMenuAndReturnFocusToTheTrigger()
        {
            await Expect(panel).ToBeHiddenAsync();
            await Expect(trigger).ToBeFocusedAsync();
        }

        void ItShouldHaveBrokenNoRule()
        {
            app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
            app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
        }
    }

    [Test]
    public async Task GivenSomeoneSignedIn_WhenSigningOutFromTheAvatarMenu()
    {
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory());
        IPage page = app.Page;
        List<IRequest> signOuts = [];

        // The test host signs in with a stand-in scheme that has no identity provider to sign out of, so the
        // request is answered here: what matters is that the menu sends the person's sign-out as a POST
        await page.RouteAsync("**/auth/logout", async route =>
        {
            signOuts.Add(route.Request);
            await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "text/html", Body = "<p data-testid=\"signed-out\">Signed out</p>" });
        });

        await page.GotoAsync("/");
        await Expect(page.GetByTestId("sign-out-button")).ToBeHiddenAsync();

        await page.GetByTestId("mnl-user-avatar").ClickAsync();
        await page.GetByTestId("sign-out-button").ClickAsync();

        await Expect(page.GetByTestId("signed-out")).ToBeVisibleAsync();
        signOuts.ShouldHaveSingleItem().Method.ShouldBe("POST");
        new Uri(signOuts[0].Url).AbsolutePath.ShouldBe("/auth/logout");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
    }
}
