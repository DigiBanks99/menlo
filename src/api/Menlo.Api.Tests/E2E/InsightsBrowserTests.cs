using Menlo.Api.Insights;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Insights;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    public async Task AStoryIsPutAwayUndoneAndBroughtBack(int width)
    {
        await using AppSession app = await browser.StartAsync(
            insights.CreateFactoryOn(await insights.CopyAsync()), new ViewportSize { Width = width, Height = 844 });
        IPage page = app.Page;
        await page.GotoAsync("/insights");
        ILocator story = page.Locator("[data-testid='mnl-story-panel-open'] h3");
        ILocator count = page.Locator("#insights-panel-tab-thinking .mnl-story-panel__tab-count");
        await Expect(story).ToHaveTextAsync("Groceries rose faster than inflation");

        await PressAsync(page.GetByTestId("insights-got-it"));
        await ItShouldBeAway();
        await page.UrlMatchesAsync("/insights\\?year=2028&tab=thinking$");

        await PressAsync(page.GetByTestId("insights-undo"));
        await Expect(story).ToHaveTextAsync("Groceries rose faster than inflation");
        await Expect(count).ToHaveTextAsync("8");
        await Expect(page.GetByTestId("mnl-story-panel-title")).ToBeFocusedAsync();
        await Expect(page.GetByTestId("mnl-toast")).ToHaveCountAsync(0);

        await PressAsync(page.GetByTestId("insights-got-it"));
        await ItShouldBeAway();
        await PressAsync(page.GetByTestId("mnl-story-panel-switch"));
        await Expect(page.GetByTestId("mnl-story-panel-row")).ToHaveCountAsync(7);
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBe(width);

        await PressAsync(page.GetByTestId("insights-bring-back"));
        await Expect(page.GetByTestId("mnl-story-panel-row")).ToHaveCountAsync(8);
        await Expect(page.GetByTestId("mnl-story-panel-away")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("mnl-story-panel-title")).ToBeFocusedAsync();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldBeAway()
        {
            await Expect(story).ToHaveTextAsync("Member B's income is below plan");
            await Expect(count).ToHaveTextAsync("7");
            await Expect(page.GetByTestId("mnl-story-panel-title")).ToBeFocusedAsync();
            await Expect(page.GetByTestId("mnl-toast")).ToContainTextAsync("Put away for everyone.");
        }

        async Task PressAsync(ILocator control)
        {
            await control.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await app.HtmxIdleAsync();
        }
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task TheFiguresOfAStoryOpenAndGoBackToIt(ColorScheme scheme)
    {
        await using AppSession app = await browser.StartAsync(insights.CreateFactory(), new ViewportSize { Width = 390, Height = 844 }, scheme);
        IPage page = app.Page;
        await page.GotoAsync("/insights?year=2028&tab=thinking&item=3");
        ILocator story = page.Locator("[data-testid='mnl-story-panel-open'] h3");
        await Expect(story).ToHaveTextAsync("School fees went up and stayed up");

        await page.GetByTestId("mnl-story-panel-more").ClickAsync();
        await Expect(page.GetByTestId("line-figures-title")).ToHaveTextAsync("School fees");
        await Expect(page.GetByTestId("line-figures-chart")).ToBeVisibleAsync();
        await page.GetByTestId("line-figures-table").Locator("summary").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Cell, new() { Name = "R 5 000.00" }).First).ToBeVisibleAsync();
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBe(390);

        await page.GetByTestId("line-figures-back").ClickAsync();
        await Expect(story).ToHaveTextAsync("School fees went up and stayed up");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    [Arguments(390, ColorScheme.Light)]
    [Arguments(1_280, ColorScheme.Dark)]
    public async Task AYearIsWorkedOutAgainWhileThePageIsUsedAndThenShowsTheNewResult(int width, ColorScheme scheme)
    {
        FixedTimeProvider clock = new(new DateTimeOffset(2028, 10, 3, 0, 14, 0, TimeSpan.Zero));
        ScriptedInflation inflation = new();
        PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(
            await insights.CopyAsync(),
            clock: clock,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IInflationRates>(inflation)));
        await using AppSession app = await browser.StartAsync(factory, new ViewportSize { Width = width, Height = 844 }, scheme);
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();
        runs.StartOrJoin(2028);
        await runs.WhenIdleAsync();
        clock.Now = new DateTimeOffset(2028, 10, 10, 10, 0, 0, TimeSpan.Zero);
        TaskCompletionSource<Inflation?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        inflation.Answer = (_, _) => gate.Task;
        IPage page = app.Page;
        await page.GotoAsync("/insights");
        await page.EvaluateAsync("() => { window.stayed = true; }");
        ILocator text = page.GetByTestId("insights-run-text");
        ILocator start = page.GetByTestId("insights-run-start");
        await Expect(text).ToHaveTextAsync("Worked out on 3 October");

        await start.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(text).ToHaveTextAsync("Working it out…");
        await Expect(start).ToBeDisabledAsync();
        await Expect(start).ToBeFocusedAsync();
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).ShouldBe(width);

        await page.Locator("#insights-panel-tab-well").ClickAsync();
        await Expect(page.Locator("[data-testid='mnl-story-panel-open'] h3")).ToHaveTextAsync("Fuel is better than plan");
        await Expect(page.GetByTestId("insights-inflation")).ToHaveCountAsync(0);
        gate.SetResult(null);

        LocatorAssertionsToHaveTextOptions patient = new() { Timeout = 15_000 };
        await Expect(text).ToHaveTextAsync("Worked out today at 12:00", patient);
        await Expect(page.GetByTestId("insights-inflation")).ToContainTextAsync("Costs aren't compared with inflation");
        await Expect(page.Locator("[data-testid='mnl-story-panel-open'] h3")).ToHaveTextAsync("Fuel is better than plan");
        await Expect(start).ToBeEnabledAsync();
        await page.UrlMatchesAsync("/insights\\?year=2028&tab=well$");
        (await page.EvaluateAsync<bool>("() => window.stayed === true")).ShouldBeTrue();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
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
