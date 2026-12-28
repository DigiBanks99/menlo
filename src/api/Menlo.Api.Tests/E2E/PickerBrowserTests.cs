using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The design system's picker in a real browser, on the gallery: the keyboard, closing it, and its place on a phone.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class PickerBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> GalleryOn = new() { ["Features:DesignGallery"] = "true" };

    [Test]
    [Arguments("Enter")]
    [Arguments("Space")]
    public async Task GivenAPicker_WhenOpeningItWithTheKeyboard_ThenEscapeAndAClickOutsideCloseIt(string key)
    {
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(GalleryOn));
        IPage page = app.Page;
        await page.GotoAsync("/design");
        ILocator button = page.GetByRole(AriaRole.Button, new() { Name = "Whose month: Member A" });
        ILocator menu = page.GetByRole(AriaRole.Group, new() { Name = "Whose month" });

        await button.FocusAsync();
        await page.Keyboard.PressAsync(key);
        await Expect(menu).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Tab");
        await Expect(menu.GetByRole(AriaRole.Link).First).ToBeFocusedAsync();

        await page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToBeHiddenAsync();
        await Expect(button).ToBeFocusedAsync();

        await page.Keyboard.PressAsync(key);
        await Expect(menu).ToBeVisibleAsync();
        await page.Mouse.ClickAsync(2, 2);
        await Expect(menu).ToBeHiddenAsync();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    [Arguments("picker-net")]
    [Arguments("picker-dot")]
    public async Task GivenAPhone_WhenThePickerIsOpen_ThenItsMenuIsInsideTheScreen(string picker)
    {
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(GalleryOn),
            viewport: new ViewportSize { Width = 390, Height = 844 });
        IPage page = app.Page;
        await page.GotoAsync("/design");

        await page.GetByTestId(picker).GetByTestId("mnl-menu-trigger").ClickAsync();
        ILocator menu = page.GetByTestId(picker).GetByTestId("mnl-menu-panel");
        await Expect(menu).ToBeVisibleAsync();

        LocatorBoundingBoxResult box = (await menu.BoundingBoxAsync()).ShouldNotBeNull();
        box.X.ShouldBeGreaterThanOrEqualTo(0);
        box.Y.ShouldBeGreaterThanOrEqualTo(0);
        (box.X + box.Width).ShouldBeLessThanOrEqualTo(390);
        (box.Y + box.Height).ShouldBeLessThanOrEqualTo(844);
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }
}
