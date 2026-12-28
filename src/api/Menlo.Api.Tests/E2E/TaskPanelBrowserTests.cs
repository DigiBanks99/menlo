using Menlo.Api.Tests.Fixtures;
using Microsoft.Playwright;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The design system's task panel in a real browser, on the gallery: how it lines up, and where focus goes when the
/// control that had it is swapped away.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class TaskPanelBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    [Test]
    public async Task OnADesktopTheButtonsOfAllRowsLineUp()
    {
        await using AppSession app = await OpenGalleryAsync(1440);
        ILocator rows = app.Page.GetByTestId("tasks-all").GetByTestId("mnl-task-panel-row");
        await Assertions.Expect(rows).ToHaveCountAsync(6);

        double[][] first = await rows.EvaluateAllAsync<double[][]>(Boxes, true);
        double[][] all = await rows.EvaluateAllAsync<double[][]>(Boxes, false);

        first.Length.ShouldBe(6);
        all.Length.ShouldBe(8);
        first.ShouldAllBe(box => Math.Abs(box[0] - first[0][0]) < 0.5);
        all.ShouldAllBe(box => Math.Abs(box[1] - all[0][1]) < 0.5);
    }

    [Test]
    [Arguments(390)]
    [Arguments(820)]
    public async Task OnANarrowScreenNothingScrollsSideways(int width)
    {
        await using AppSession app = await OpenGalleryAsync(width);
        IPage page = app.Page;

        foreach (string panel in new[] { "gallery-tasks", "tasks-all", "tasks-last", "tasks-single", "tasks-none" })
        {
            // The panel clips what is too wide, so its own overflow is what counts
            int hidden = await page.GetByTestId(panel).EvaluateAsync<int>("panel => panel.scrollWidth - panel.clientWidth");
            hidden.ShouldBe(0, $"{panel} at {width}px");
        }

        await Assertions.Expect(page.GetByTestId("tasks-last").GetByTestId("mnl-task-panel-queue")).ToBeHiddenAsync();
        (await page.EvaluateAsync<int>("document.documentElement.scrollWidth - document.documentElement.clientWidth")).ShouldBe(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WhenATaskIsDoneFocusGoesToTheTitle(bool all)
    {
        await using AppSession app = await OpenGalleryAsync(1440);
        ILocator panel = app.Page.GetByTestId("gallery-tasks");
        ILocator title = panel.GetByTestId("mnl-task-panel-title");
        if (all)
        {
            await panel.GetByTestId("mnl-task-panel-switch").ClickAsync();
            await Assertions.Expect(panel.GetByTestId("mnl-task-panel-row")).ToHaveCountAsync(6);
        }

        await panel.GetByTestId("task-done").First.FocusAsync();
        await app.Page.Keyboard.PressAsync("Enter");

        await Assertions.Expect(title).ToHaveTextAsync("5 things to do");
        await Assertions.Expect(title).ToBeFocusedAsync();

        // A second Enter must not act on a task nobody read
        await app.Page.Keyboard.PressAsync("Enter");
        await app.HtmxIdleAsync();
        await Assertions.Expect(title).ToHaveTextAsync("5 things to do");
    }

    [Test]
    public async Task WhenSkipOrSeeAllIsUsedFocusStaysOnIt()
    {
        await using AppSession app = await OpenGalleryAsync(1440);
        ILocator panel = app.Page.GetByTestId("gallery-tasks");
        ILocator next = panel.GetByTestId("mnl-task-panel-next");
        ILocator all = panel.GetByTestId("mnl-task-panel-switch");

        await next.FocusAsync();
        await app.Page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(panel.GetByTestId("mnl-task-panel-count")).ToHaveTextAsync("2 of 6");
        await Assertions.Expect(next).ToBeFocusedAsync();

        await all.FocusAsync();
        await app.Page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(all).ToHaveTextAsync("One at a time");
        await Assertions.Expect(all).ToBeFocusedAsync();
    }

    // The left edge and width of each row's first button, or of every button
    private const string Boxes =
        """
        (rows, firstOnly) => rows
          .flatMap(row => [...row.querySelectorAll('button')].slice(0, firstOnly ? 1 : undefined))
          .map(button => button.getBoundingClientRect())
          .map(box => [box.left, box.width])
        """;

    private async Task<AppSession> OpenGalleryAsync(int width)
    {
        PostgresTestWebApplicationFactory factory =
            fixture.CreateFactory(new Dictionary<string, string?> { ["Features:DesignGallery"] = "true" });
        AppSession app = await browser.StartAsync(factory, new ViewportSize { Width = width, Height = 900 });
        await app.Page.GotoAsync("/design");
        return app;
    }
}
