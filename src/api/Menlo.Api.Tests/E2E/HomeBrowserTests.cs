using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Home in a real browser, on a phone.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class HomeBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task OnAPhoneHomeFitsTheScreenWithoutErrors(ColorScheme scheme)
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "true" },
            new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        await using AppSession app = await browser.StartAsync(factory, new ViewportSize { Width = 390, Height = 844 }, scheme);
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
}
