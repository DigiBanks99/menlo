using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Settings in a real browser: opened from the menu on a phone, with a value entered using only the keyboard.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class SettingsBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AValueIsEnteredWithOnlyTheKeyboardOnAPhone(ColorScheme scheme)
    {
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(
                new Dictionary<string, string?> { ["Features:Budget"] = "true" },
                new DateTimeOffset(2027, 3, 15, 10, 0, 0, TimeSpan.Zero)),
            new ViewportSize { Width = 390, Height = 820 },
            scheme);
        await GlobalVariablesInTests.ClearAsync(app.Services);
        IPage page = app.Page;
        ILocator interest = page.GetByTestId("global-variable-interest-rate");
        ILocator button = interest.GetByTestId("global-variable-change");
        ILocator percent = page.GetByTestId("global-variable-percent");

        await page.GotoAsync("/");
        await page.GetByTestId("mnl-user-menu").GetByTestId("mnl-menu-trigger").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.GetByTestId("mnl-drawer-item-/settings").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(interest.GetByTestId("global-variable-none")).ToHaveTextAsync("No value yet");
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/settings/global-variables$"));
        await ItShouldFitTheScreen();

        await button.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(percent).ToBeFocusedAsync();
        await ItShouldFitTheScreen();

        // Not a percentage: the form stays open and says what is wrong
        await page.Keyboard.TypeAsync("ten");
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("error-percent")).ToBeVisibleAsync();

        await percent.FocusAsync();
        await page.Keyboard.PressAsync("ControlOrMeta+a");
        await page.Keyboard.TypeAsync("10,25");
        await page.Keyboard.PressAsync("Enter");
        await Expect(interest.GetByTestId("global-variable-coming")).ToHaveTextAsync("From 1 April 2027: 10.25%");
        await app.HtmxIdleAsync();

        await Expect(page.GetByTestId("global-variable-panel")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("global-variables")).ToHaveCountAsync(1);
        await Expect(button).ToBeFocusedAsync();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldFitTheScreen() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    public async Task AValueIsCorrectedAndRemovedWithOnlyTheKeyboardOnAPhone()
    {
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(
                new Dictionary<string, string?> { ["Features:Budget"] = "true" },
                new DateTimeOffset(2027, 7, 15, 10, 0, 0, TimeSpan.Zero)),
            new ViewportSize { Width = 390, Height = 820 });
        await GlobalVariablesInTests.ClearAsync(app.Services);
        await GlobalVariablesInTests.AddInterestAsync(app.Services, 10.5m, new DateOnly(2027, 1, 1));
        await GlobalVariablesInTests.AddInterestAsync(app.Services, 10.25m, new DateOnly(2027, 6, 1));
        IPage page = app.Page;
        ILocator interest = page.GetByTestId("global-variable-interest-rate");
        ILocator toggle = interest.GetByTestId("global-variable-history-toggle");
        ILocator rows = interest.GetByTestId("global-variable-history-row");
        ILocator edit = rows.First.GetByTestId("history-edit");
        ILocator percent = page.GetByTestId("global-variable-percent");

        await page.GotoAsync("/settings/global-variables");
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(rows).ToHaveCountAsync(2);
        await app.HtmxIdleAsync();
        await Expect(toggle).ToBeFocusedAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("history=interest-rate$"));
        await ItShouldFitTheScreen();

        await edit.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(percent).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ControlOrMeta+a");
        await page.Keyboard.TypeAsync("9,75");
        await page.Keyboard.PressAsync("Enter");
        await Expect(interest.GetByTestId("global-variable-value")).ToHaveTextAsync("9.75%");
        await app.HtmxIdleAsync();
        await Expect(edit).ToBeFocusedAsync();

        await page.Keyboard.PressAsync("Enter");
        await Expect(percent).ToBeFocusedAsync();
        await page.GetByTestId("global-variable-remove").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("global-variable-remove-question")).ToBeFocusedAsync();
        await Expect(page.GetByTestId("global-variable-remove-afterwards")).ToHaveTextAsync("From then on, 10.50% counts again.");
        await ItShouldFitTheScreen();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Tab");
        await Expect(page.GetByTestId("global-variable-remove-confirm")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(interest.GetByTestId("global-variable-value")).ToHaveTextAsync("10.50%");
        await app.HtmxIdleAsync();

        await Expect(rows).ToHaveCountAsync(1);
        await Expect(page.GetByTestId("global-variable-panel")).ToHaveCountAsync(0);
        await Expect(interest.GetByTestId("global-variable-name")).ToBeFocusedAsync();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldFitTheScreen() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    public async Task MembersGetTheirSalaryIncreasesWithOnlyTheKeyboardOnAPhone()
    {
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(
                new Dictionary<string, string?> { ["Features:Budget"] = "true" },
                new DateTimeOffset(2027, 7, 15, 10, 0, 0, TimeSpan.Zero)),
            new ViewportSize { Width = 390, Height = 820 });
        await GlobalVariablesInTests.ClearAsync(app.Services);
        Guid anna = await GlobalVariablesInTests.AddMemberAsync(app.Services, "Anna");
        Guid ben = await GlobalVariablesInTests.AddMemberAsync(app.Services, "Ben");
        IPage page = app.Page;
        ILocator change = page.GetByTestId("global-variable-salary-increase").GetByTestId("global-variable-change");

        await page.GotoAsync("/settings/global-variables");
        await change.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("global-variable-panel")).ToBeVisibleAsync();
        await app.HtmxIdleAsync();

        await AddAsync(anna, 0, "January", "5");
        await AddAsync(anna, 1, "July", "6,5");
        await AddAsync(ben, 0, "March", "4");
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();

        // Enter in a field saves, and doesn't add or remove an increase
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByTestId("global-variable-panel")).ToHaveCountAsync(0);
        await app.HtmxIdleAsync();

        await Expect(change).ToBeFocusedAsync();
        await Expect(page.GetByTestId("global-variable-salary-increase").GetByTestId("global-variable-coming"))
            .ToHaveTextAsync("From 1 January 2028: Anna: January 5%, July 6.5%; Ben: March 4%");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task AddAsync(Guid member, int position, string month, string percent)
        {
            ILocator fields = page.GetByTestId($"salary-member-{member}");
            await fields.GetByTestId("salary-increase-add").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Expect(fields.GetByTestId("salary-increase-month")).ToHaveCountAsync(position + 1);
            await app.HtmxIdleAsync();
            await Expect(fields.GetByTestId("salary-increase-month").Nth(position)).ToBeFocusedAsync();
            await page.Keyboard.TypeAsync(month);
            await page.Keyboard.PressAsync("Tab");
            await page.Keyboard.TypeAsync(percent);
        }
    }
}
