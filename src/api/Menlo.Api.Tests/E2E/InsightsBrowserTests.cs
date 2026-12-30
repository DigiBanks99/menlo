using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Insights in a real browser, on the made-up household: choosing a year, and its layout on a phone.
/// </summary>
[ClassDataSource<InsightsFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class InsightsBrowserTests(InsightsFixture insights, BrowserFixture browser) : TestFixture
{
    [Test]
    public async Task ChoosingAnEarlierYearChangesThePageInPlaceAndAReloadKeepsIt()
    {
        await using AppSession app = await browser.StartAsync(insights.CreateFactory());
        IPage page = app.Page;
        await page.GotoAsync("/insights");
        await page.EvaluateAsync("() => { window.stayed = true; }");

        await page.GetByTestId("insights-year-button").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.Locator("[data-testid='insights-year'][href='/insights?year=2026']").FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await ItShouldShow2026();
        (await page.EvaluateAsync<bool>("() => window.stayed === true")).ShouldBeTrue();
        await Expect(page.GetByTestId("insights-year-button")).ToBeFocusedAsync();

        await page.ReloadAsync();
        await ItShouldShow2026();
        await Expect(page.GetByTestId("insights-year-button")).Not.ToBeFocusedAsync();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldShow2026()
        {
            await Expect(page.GetByTestId("insights-question")).ToHaveTextAsync("How did we do in 2026?");
            await Expect(page.GetByTestId("insights-year-current")).ToHaveTextAsync("2026");
            await page.UrlMatchesAsync("/insights\\?year=2026$");
        }
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task OnAPhoneNothingScrollsSideways(ColorScheme scheme)
    {
        await using AppSession app = await browser.StartAsync(insights.CreateFactory(), new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;

        await page.GotoAsync("/insights?year=2025");

        await Expect(page.GetByTestId("insights-banner")).ToBeVisibleAsync();
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBe(390);
        foreach (string net in new[] { "insights-recorded-net", "insights-planned-net" })
        {
            (await page.GetByTestId(net).Locator(".mnl-stat__value").EvaluateAsync<bool>("value => value.scrollWidth <= value.clientWidth")).ShouldBeTrue();
        }

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }
}
