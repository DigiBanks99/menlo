using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Home in a real browser: choosing whose month it shows, and its layout on a phone.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class HomeBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    public async Task ChoosingAMemberChangesTheFiguresInPlaceAndAReloadKeepsThem()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(July(year));
        IPage page = app.Page;
        HomeMonth month = await FuelPaidByBenAsync(app.Services, year);
        await page.GotoAsync("/settings/global-variables");
        await page.GotoAsync("/");
        await page.EvaluateAsync("() => { window.stayed = true; }");

        await page.GetByTestId("home-view-button").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.Locator($"[data-testid='home-view'][href='/?view={month.Ben}']").FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await ItShouldShowBensMonth();
        (await page.EvaluateAsync<bool>("() => window.stayed === true")).ShouldBeTrue();
        await Expect(page.GetByTestId("home-view-button")).ToBeFocusedAsync();

        await page.ReloadAsync();
        await ItShouldShowBensMonth();
        await Expect(page.GetByTestId("home-view-button")).Not.ToBeFocusedAsync();

        await page.GoBackAsync();
        await page.UrlMatchesAsync("/settings/global-variables$");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldShowBensMonth()
        {
            await Expect(page.GetByTestId("home-view-current")).ToHaveTextAsync("Ben");
            await Expect(page.GetByTestId("home-judgement")).ToHaveTextAsync("Well worse than plan");
            await page.UrlMatchesAsync($"/\\?view={month.Ben}$");
        }
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task OnAPhoneTheOpenPickerIsInsideTheScreen(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(July(year), new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;
        await FuelPaidByBenAsync(app.Services, year);

        await page.GotoAsync("/");
        await page.GetByTestId("home-view-button").ClickAsync();
        ILocator menu = page.GetByRole(AriaRole.Group, new() { Name = "Whose month" });

        await Expect(menu).ToBeVisibleAsync();
        LocatorBoundingBoxResult box = (await menu.BoundingBoxAsync()).ShouldNotBeNull();
        box.X.ShouldBeGreaterThanOrEqualTo(0);
        box.Y.ShouldBeGreaterThanOrEqualTo(0);
        (box.X + box.Width).ShouldBeLessThanOrEqualTo(390);
        (box.Y + box.Height).ShouldBeLessThanOrEqualTo(844);
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task OnAPhoneHomeFitsTheScreenWithoutErrors(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(July(year), new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 7);
        await month.PlanAsync("Work", "Side job", LineDirection.Income, 1_250_000);
        await month.PlanAsync("Car", "Fuel for the car and for the generator at home", LineDirection.Expense, 1_000);
        await month.PayAsync("Fuel for the car and for the generator at home", 990_000);

        await page.GotoAsync("/");
        await app.HtmxIdleAsync();

        await Expect(page.GetByTestId("home-judgement")).ToHaveTextAsync("Well worse than plan");
        await ItShouldNotScrollSideways();
        await ItShouldPutTheNetsSideBySideAndTheDifferenceUnderThem();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();

        async Task ItShouldPutTheNetsSideBySideAndTheDifferenceUnderThem()
        {
            LocatorBoundingBoxResult expected = await BoxAsync("home-expected-net");
            LocatorBoundingBoxResult planned = await BoxAsync("home-planned-net");
            LocatorBoundingBoxResult difference = await BoxAsync("home-difference");
            planned.Y.ShouldBe(expected.Y, tolerance: 1);
            planned.X.ShouldBeGreaterThan(expected.X + expected.Width);
            difference.Y.ShouldBeGreaterThan(expected.Y + expected.Height);
        }

        async Task<LocatorBoundingBoxResult> BoxAsync(string testId) =>
            (await page.GetByTestId(testId).BoundingBoxAsync()).ShouldNotBeNull();
    }

    private PostgresTestWebApplicationFactory July(int year) => fixture.CreateFactory(
        new Dictionary<string, string?> { ["Features:Budget"] = "true" },
        new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));

    // Ben paid all of a line he and Anna share, so his month is worse than planned and hers is better
    private static async Task<HomeMonth> FuelPaidByBenAsync(IServiceProvider services, int year)
    {
        HomeMonth month = await HomeMonth.CreateAsync(services, year, 7);
        await month.PlanAsync("Work", "Side job", LineDirection.Income, 6_000);
        await month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await month.PayAsync("Fuel", 1_000, month.Ben);
        return month;
    }
}
