using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The budget's tasks on Home in a real browser: doing them there, opening the budget page at the right row, and a
/// household going through its whole month on a phone.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[NotInParallel(["Receipts", "Statements"])]
[Category("E2E")]
public sealed class HomeBudgetTasksBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    [Test]
    public async Task ItHappenedMovesToTheNextTaskWithCurrentFiguresAndNoPageReload()
    {
        int year = TestYears.NextWithTheYearsAround();
        await using AppSession app = await browser.StartAsync(July(year));
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 7);
        await month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await month.ExpectAsync("New job", 6);
        await month.ExpectAsync("Tenant moves in", 6);
        IPage page = app.Page;
        await page.GotoAsync("/");
        await page.EvaluateAsync("() => { window.stayed = true; }");
        await Expect(OpenTask(page)).ToHaveTextAsync("Did \"New job\" happen in June?");
        await Expect(page.GetByTestId("home-expected-net")).ToContainTextAsync("1 000");
        await month.PayAsync("Fuel", 1_100);

        await Button(page, "It happened").ClickAsync();

        await Expect(OpenTask(page)).ToHaveTextAsync("Did \"Tenant moves in\" happen in June?");
        await Expect(page.GetByTestId("mnl-toast")).ToContainTextAsync("New job has happened.");
        await Expect(page.GetByTestId("home-expected-net")).ToContainTextAsync("1 100");
        await Expect(page.GetByTestId("mnl-task-panel-title")).ToBeFocusedAsync();
        (await page.EvaluateAsync<bool>("() => window.stayed === true")).ShouldBeTrue();
        ItShouldHaveLoggedNoErrors(app);
    }

    [Test]
    public async Task DismissDoesNothingUntilItIsConfirmed()
    {
        int year = TestYears.NextWithTheYearsAround();
        await using AppSession app = await browser.StartAsync(July(year));
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 7);
        await month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await month.PayAsync("Fuel", 1_600);
        await month.SuggestAsync("Fuel", "Drive less");
        IPage page = app.Page;
        List<string> asked = [];
        page.Dialog += (_, dialog) =>
        {
            asked.Add(dialog.Message);
            _ = asked.Count == 1 ? dialog.DismissAsync() : dialog.AcceptAsync();
        };

        await page.GotoAsync("/");
        await Button(page, "Dismiss").ClickAsync();
        await app.HtmxIdleAsync();
        await Expect(OpenTask(page)).ToHaveTextAsync("Drive less");
        await page.ReloadAsync();
        await Expect(OpenTask(page)).ToHaveTextAsync("Drive less");

        await Button(page, "Dismiss").ClickAsync();
        await Expect(OpenTask(page)).ToHaveTextAsync("Fuel is off plan");
        await Expect(page.GetByTestId("mnl-task-panel-title")).ToBeFocusedAsync();
        asked.ShouldBe(Enumerable.Repeat("Dismiss Drive less and the changes in it? The plan stays as it is.", 2));
        ItShouldHaveLoggedNoErrors(app);
    }

    [Test]
    [MatrixDataSource]
    public async Task AButtonOpensTheBudgetPageAtItsRow(
        [Matrix("See the line", "See suggestion", "Move the date")] string button,
        [Matrix(390, 1280)] int width)
    {
        int year = TestYears.NextWithTheYearsAround();
        await using AppSession app = await browser.StartAsync(July(year), new ViewportSize { Width = width, Height = 844 });
        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 7);
        string[] many = [.. Enumerable.Range(10, 14).Select(number => $"Cost {number}")];
        foreach (string line in many)
        {
            await month.PlanAsync("Car", line, LineDirection.Expense, 1_000);
            await month.SuggestAsync(line, $"Plan for {line}");
            await month.ExpectAsync($"Event {line}", 6);
        }

        await month.PlanAsync("Car", "Water", LineDirection.Expense, 1_000);
        await month.PayAsync("Water", 1_600);
        IPage page = app.Page;
        await page.GotoAsync("/?all=true");
        (string task, string row) = button switch
        {
            "See the line" => ("Water is off plan", "budget-line-name"),
            "See suggestion" => ("Plan for Cost 23", "budget-proposal"),
            _ => ("Event Cost 23", "budget-trigger")
        };

        await Button(page.GetByTestId("mnl-task-panel-row").Filter(new() { HasText = task }), button).ClickAsync();

        ILocator target = page.GetByTestId(row).Filter(new() { HasText = task.Replace(" is off plan", string.Empty, StringComparison.Ordinal) });
        await Expect(target).ToBeInViewportAsync(new() { Ratio = 0.5f });
        if (button == "See the line")
        {
            await Expect(page.GetByTestId("budget-payments-row")).ToBeInViewportAsync();
        }

        ItShouldHaveLoggedNoErrors(app);
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AHouseholdGoesThroughItsMonthOnAPhone(ColorScheme scheme)
    {
        int year = TestYears.NextWithTheYearsAround();
        await using AppSession app = await browser.StartAsync(July(year), Phone, scheme);
        IPage page = app.Page;
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        ILocator expected = page.GetByTestId("home-expected-net");
        ILocator title = page.GetByTestId("mnl-task-panel-title");

        await page.GotoAsync("/");
        await ItShouldOfferToCreateTheBudgetWithoutFigures();

        HomeMonth month = await HomeMonth.CreateAsync(app.Services, year, 7);
        await month.PlanAsync("Work", "Side job", LineDirection.Income, 5_000);
        await month.PlanAsync("Groceries", "Food", LineDirection.Expense, 3_000);
        await month.PlanAsync("Home", "Garden", LineDirection.Expense, 1_000);
        await month.PlanAsync("Home", "Holiday", LineDirection.Expense, 4_000);
        await ItShouldBeOnPlanBelowZeroWithNothingToDo();
        await ItShouldCountALineAsItsPlanOrWhatIsRecorded();
        await ItShouldShowAMembersMonthAndKeepItOnAReload();

        await AddTasksAsync();
        await ItShouldListEveryTaskWorstFirstAndGoBackToOne();
        await ItShouldDoATaskOnHome("It happened", "Tenant moves in has happened.", 5);
        await ItShouldDoATaskOnHome("Dismiss", "Dismissed Plan for what Food costs.", 5);
        ItShouldHaveLoggedNoErrors(app);

        async Task ItShouldOfferToCreateTheBudgetWithoutFigures()
        {
            await Expect(page.GetByTestId("home-create-budget")).ToBeVisibleAsync();
            await Expect(expected).ToHaveCountAsync(0);
        }

        async Task ItShouldBeOnPlanBelowZeroWithNothingToDo()
        {
            await page.ReloadAsync();
            await Expect(page.GetByTestId("home-judgement")).ToHaveTextAsync("On plan");
            await Expect(expected).ToContainTextAsync("−R 3 000");
            await Expect(page.GetByTestId("home-planned-net")).ToContainTextAsync("−R 3 000");
            await Expect(title).ToHaveTextAsync("Nothing needs your attention");
            await ItShouldNotScrollSideways();
        }

        async Task ItShouldCountALineAsItsPlanOrWhatIsRecorded()
        {
            await month.PayAsync("Food", 200);
            await page.ReloadAsync();
            await Expect(expected).ToContainTextAsync("−R 3 000");

            await page.GotoAsync(BudgetLinks.Line(year, 7, [month.CategoryOf("Home")], month.LineOf("Garden")));
            await page.GetByTestId("budget-payments-nothing").ClickAsync();
            await Expect(page.GetByTestId("mnl-toast")).ToBeVisibleAsync();
            await page.GotoAsync("/");
            await Expect(expected).ToContainTextAsync("−R 2 000");

            await month.PayAsync("Food", 3_400);
            await page.ReloadAsync();
            await Expect(expected).ToContainTextAsync("−R 2 600");
            await Expect(page.GetByTestId("home-difference")).ToContainTextAsync("Garden");
            await Expect(page.GetByTestId("home-difference")).ToContainTextAsync("Food");
        }

        async Task ItShouldShowAMembersMonthAndKeepItOnAReload()
        {
            string before = await expected.InnerTextAsync();
            await page.GetByTestId("home-view-button").ClickAsync();
            ILocator household = page.GetByTestId("home-view").First;
            ILocator ben = page.Locator($"#home-view-{month.Ben}");
            await Expect(household.GetByTestId("home-view-judgement")).ToHaveTextAsync("Better than plan");
            await Expect(ben.GetByTestId("home-view-judgement")).ToHaveTextAsync("Better than plan");
            await ben.ClickAsync();
            await Expect(page.GetByTestId("home-view-current")).ToHaveTextAsync("Ben");
            await Expect(expected).Not.ToHaveTextAsync(before);
            await Expect(title).ToHaveTextAsync("No problems, a few things to do soon");
            await page.ReloadAsync();
            await Expect(page.GetByTestId("home-view-current")).ToHaveTextAsync("Ben");
        }

        async Task AddTasksAsync()
        {
            HomeToDo toDo = new(app.Services, month.Anna);
            await toDo.AddReceiptAsync(new(year, 5, 20));
            await toDo.AddStatementAsync(uploaded: new(year, 7, 2), lastDay: new(year, 6, 30));
            await toDo.AddReceiptAsync(new(year, 7, 13));
            await month.ExpectAsync("Tenant moves in", 6);
            await month.SuggestAsync("Food", "Plan for what Food costs");
            await month.SuggestAsync("Holiday", "Plan for Holiday");
        }

        async Task ItShouldListEveryTaskWorstFirstAndGoBackToOne()
        {
            await page.ReloadAsync();
            await page.GetByTestId("mnl-task-panel-switch").ClickAsync();
            await Expect(page.GetByTestId("mnl-task-panel-row").GetByRole(AriaRole.Heading)).ToHaveTextAsync(
            [
                "A receipt from May is still unchecked",
                "Did \"Tenant moves in\" happen in June?",
                "Finish June's statement",
                "Plan for what Food costs",
                "1 receipt to check",
                "Plan for Holiday"
            ]);
            await Expect(page.Locator(".mnl-task-panel__level")).ToHaveTextAsync(
                ["Problem", "Do soon", "Do soon", "Do soon", "When you have time", "When you have time"]);
            await ItShouldNotScrollSideways();
            await page.GetByTestId("mnl-task-panel-switch").ClickAsync();
            await Expect(OpenTask(page)).ToHaveTextAsync("A receipt from May is still unchecked");
            await page.GetByTestId("mnl-task-panel-switch").ClickAsync();
        }

        async Task ItShouldDoATaskOnHome(string button, string toast, int left)
        {
            await Button(page, button).First.ClickAsync();
            await Expect(page.GetByTestId("mnl-toast").Filter(new() { HasText = toast })).ToBeVisibleAsync();
            await Expect(page.GetByTestId("mnl-task-panel-row")).ToHaveCountAsync(left);
            await Expect(title).ToBeFocusedAsync();
            await Expect(page.GetByTestId("home-view-current")).ToHaveTextAsync("Ben");
        }

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    private static ILocator OpenTask(IPage page) => page.GetByTestId("mnl-task-panel-open").GetByRole(AriaRole.Heading);

    private static ILocator Button(IPage page, string text) => page.GetByTestId("home-task-action").Filter(new() { HasText = text });

    private static ILocator Button(ILocator task, string text) => task.GetByTestId("home-task-action").Filter(new() { HasText = text });

    private static void ItShouldHaveLoggedNoErrors(AppSession app)
    {
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    private PostgresTestWebApplicationFactory July(int year) => ReceiptHosts.Create(fixture, HomeHousehold.MidJuly(year));
}
