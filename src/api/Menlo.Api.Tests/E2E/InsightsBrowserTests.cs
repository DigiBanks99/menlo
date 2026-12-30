using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Insights in a real browser, on the made-up household: choosing a year, going through the stories, and its layout
/// on a phone.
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
    public async Task TheStoriesCanBeReadWithTheKeyboardAlone()
    {
        await using AppSession app = await browser.StartAsync(insights.CreateFactory());
        IPage page = app.Page;
        await page.GotoAsync("/insights");
        await page.EvaluateAsync("() => { window.stayed = true; }");
        ILocator title = page.Locator("[data-testid='mnl-story-panel-open'] h3");
        ILocator next = page.GetByTestId("mnl-story-panel-next");
        ILocator all = page.GetByTestId("mnl-story-panel-switch");
        await Expect(title).ToHaveTextAsync("Groceries rose faster than inflation");

        await PressAsync(next, "thinking&item=2");
        await Expect(title).ToHaveTextAsync("Member B's income is below plan");
        await Expect(page.GetByTestId("mnl-story-panel-count")).ToHaveTextAsync("2 of 8");

        await PressAsync(page.Locator("#insights-panel-story-8"), "thinking&item=8");
        await Expect(title).ToHaveTextAsync("Your costs grow faster than your income");
        await Expect(next).ToHaveTextAsync("Start again");

        await PressAsync(next, "thinking");
        await Expect(title).ToHaveTextAsync("Groceries rose faster than inflation");

        await PressAsync(page.Locator("#insights-panel-tab-watching"), "watching");
        await Expect(page.GetByTestId("mnl-story-panel-empty")).ToHaveTextAsync("Nothing here");

        await PressAsync(page.Locator("#insights-panel-tab-well"), "well");
        await PressAsync(all, "well&all=true");
        await Expect(page.GetByTestId("mnl-story-panel-row")).ToHaveCountAsync(7);

        await PressAsync(all, "well");
        await Expect(title).ToHaveTextAsync("Fuel is better than plan");

        (await page.EvaluateAsync<bool>("() => window.stayed === true")).ShouldBeTrue();
        await page.ReloadAsync();
        await Expect(title).ToHaveTextAsync("Fuel is better than plan");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task PressAsync(ILocator link, string state)
        {
            await link.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await page.UrlMatchesAsync($"/insights\\?year=2028&tab={state}$");
            await app.HtmxIdleAsync();
            await Expect(link).ToBeFocusedAsync();
        }
    }

    [Test]
    [Arguments(390)]
    [Arguments(1_280)]
    public async Task EveryPartOfAJoinedStoryIsShown(int width)
    {
        await using AppSession app = await browser.StartAsync(insights.CreateFactory(), new ViewportSize { Width = width, Height = 844 });
        IPage page = app.Page;

        await page.GotoAsync("/insights?year=2028&tab=thinking&item=4");

        foreach (string part in new[] { "effect", "parts", "others", "options" })
        {
            await Expect(page.GetByTestId($"mnl-story-panel-{part}")).ToBeVisibleAsync();
        }

        await Expect(page.GetByTestId("mnl-story-panel-parts").GetByRole(AriaRole.Listitem)).ToHaveCountAsync(3);
        await Expect(page.GetByTestId("mnl-story-panel-others").GetByRole(AriaRole.Listitem)).ToHaveCountAsync(2);
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBe(width);
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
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

        foreach (string state in new[] { "tab=thinking", "tab=watching", "tab=well", "tab=well&all=true" })
        {
            await page.GotoAsync($"/insights?year=2028&{state}");
            await Expect(page.GetByTestId("insights-panel")).ToBeVisibleAsync();
            (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBe(390, state);
        }

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }
}
