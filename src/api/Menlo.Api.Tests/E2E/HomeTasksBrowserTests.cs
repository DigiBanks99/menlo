using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The tasks on Home in a real browser: going through them, and doing the last one on its own page.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[NotInParallel(["Receipts", "Statements"])]
[Category("E2E")]
public sealed class HomeTasksBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    public async Task AMemberSkipsThroughTheTasksAndSeesThemAllWithoutAPageReload()
    {
        int year = TestYears.NextWithTheYearsAround();
        await using AppSession app = await browser.StartAsync(July(year));
        await AddTasksAsync(app.Services, year);
        IPage page = app.Page;
        ILocator open = page.GetByTestId("mnl-task-panel-open").GetByRole(AriaRole.Heading);
        ILocator next = page.GetByTestId("mnl-task-panel-next");
        ILocator shown = page.GetByTestId("mnl-task-panel-switch");

        await page.GotoAsync("/");
        await page.EvaluateAsync("() => { window.stayed = true; }");
        await Expect(open).ToHaveTextAsync("A receipt from May is still unchecked");
        await next.ClickAsync();
        await Expect(open).ToHaveTextAsync("Finish June's statement");
        await Expect(next).ToBeFocusedAsync();
        await next.ClickAsync();
        await Expect(open).ToHaveTextAsync("2 receipts to check");
        await page.UrlMatchesAsync("/\\?task=3$");

        await shown.ClickAsync();
        await Expect(page.GetByTestId("mnl-task-panel-row")).ToHaveCountAsync(3);
        await page.UrlMatchesAsync("/\\?task=3&all=true$");
        await shown.ClickAsync();
        await Expect(open).ToHaveTextAsync("2 receipts to check");
        await next.ClickAsync();
        await Expect(open).ToHaveTextAsync("A receipt from May is still unchecked");

        (await page.EvaluateAsync<bool>("() => window.stayed === true")).ShouldBeTrue();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task FinishingTheLastTaskOnItsOwnPageLeavesNothingToDo()
    {
        int year = TestYears.NextWithTheYearsAround();
        await using AppSession app = await browser.StartAsync(July(year));
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 7);
        await new HomeToDo(app.Services, month.Anna).AddStatementAsync(uploaded: new(year, 7, 2), lastDay: new(year, 6, 30));
        IPage page = app.Page;

        await page.GotoAsync("/");
        await page.GetByTestId("home-task-action").ClickAsync();
        await page.GetByTestId("statement-row-quick").ClickAsync();
        await Expect(page.GetByTestId("statement-confirm")).ToHaveTextAsync("Leave out 1");
        await page.GetByTestId("statement-confirm").ClickAsync();
        await Expect(page.GetByTestId("statement-finished")).ToBeVisibleAsync();
        await page.GetByTestId("mnl-nav-item-/").ClickAsync();

        await Expect(page.GetByTestId("mnl-task-panel-title")).ToHaveTextAsync("Nothing needs your attention");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    [MatrixDataSource]
    public async Task NothingScrollsSideways([Matrix(390, 820)] int width, [Matrix(ColorScheme.Light, ColorScheme.Dark)] ColorScheme scheme)
    {
        int year = TestYears.NextWithTheYearsAround();
        await using AppSession app = await browser.StartAsync(July(year), new ViewportSize { Width = width, Height = 844 }, scheme);
        await AddTasksAsync(app.Services, year);
        IPage page = app.Page;

        foreach (string url in new[] { "/", "/?all=true" })
        {
            await page.GotoAsync(url);
            await Expect(page.GetByTestId("home-tasks")).ToBeVisibleAsync();
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue(url);
        }
    }

    private PostgresTestWebApplicationFactory July(int year) =>
        ReceiptHosts.Create(fixture, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));

    // One task of each level
    private static async Task AddTasksAsync(IServiceProvider services, int year)
    {
        HomeMonth month = await HomeMonth.CreateAsync(services, year, 7);
        HomeToDo toDo = new(services, month.Anna);
        await toDo.AddReceiptAsync(new(year, 5, 20));
        await toDo.AddStatementAsync(uploaded: new(year, 7, 2), lastDay: new(year, 6, 30), rows: 6);
        await toDo.AddReceiptAsync(new(year, 7, 13));
        await toDo.AddReceiptAsync(new(year, 7, 14));
    }
}
