using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using System.Net;

namespace Menlo.Api.Tests.Ui.Home;

/// <summary>
/// The budget's lines, suggestions and triggers that need the household on Home, against a real PostgreSQL database. Today
/// is 15 July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class HomeBudgetTasksPageTests(PostgresApiFixture fixture) : TestFixture
{
    [Test]
    public async Task ALineHasOneTaskItsNewestSuggestionOrItself()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        await home.Month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await home.Month.PayAsync("Fuel", 1_600);
        await ItShouldList("Problem: Fuel is off plan");

        Guid first = await home.Month.SuggestAsync("Fuel", "Plan for what Fuel costs");
        await ItShouldList("Problem: Plan for what Fuel costs");

        Guid second = await home.Month.SuggestAsync("Fuel", "Drive less", SuggestionTrigger.NetCut);
        await ItShouldList("Problem: Drive less");

        await DismissAsync(home, second);
        await ItShouldList("Problem: Plan for what Fuel costs");

        await DismissAsync(home, first);
        await ItShouldList("Problem: Fuel is off plan");

        async Task ItShouldList(string task) => (await TasksAsync(home)).ShouldBe([task]);
    }

    [Test]
    public async Task SuggestionsOnLinesOffPlanComeLargestFirstAndOthersNewestFirst()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        foreach ((string line, decimal paid) in new[] { ("Food", 1_600m), ("Fuel", 1_900m), ("Gym", 1_000m), ("Club", 1_010m) })
        {
            await home.Month.PlanAsync("Household", line, LineDirection.Expense, 1_000);
            await home.Month.PayAsync(line, paid);
            await home.Month.SuggestAsync(line, $"Plan for {line}");
        }

        (await TasksAsync(home)).ShouldBe(
        [
            "Problem: Plan for Fuel",
            "Problem: Plan for Food",
            "When you have time: Plan for Club",
            "When you have time: Plan for Gym"
        ]);
    }

    [Test]
    public async Task ATriggerIsATaskFromTheMonthAfterItsMonthUntilItHappened()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        Guid tenant = await home.Month.ExpectAsync("Tenant moves in", 7);
        (await TasksAsync(home)).ShouldBeEmpty();

        // Midnight on 1 August in South Africa
        home.Month.Clock.Now = new DateTimeOffset(home.Year, 7, 31, 22, 0, 0, TimeSpan.Zero);
        (await TasksAsync(home)).ShouldBe(["Do soon: Did \"Tenant moves in\" happen in July?"]);

        HttpResponseMessage done = await home.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{home.Year}/triggers/{tenant}/realize");
        done.Triggers().ShouldContain("Tenant moves in has happened.");
        (await TasksAsync(home)).ShouldBeEmpty();
    }

    [Test]
    public async Task EveryButtonThatOpensThePageLeadsToTheRow()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        await home.Month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await home.Month.PlanAsync("Home", "Water", LineDirection.Expense, 1_000);
        await home.Month.PayAsync("Fuel", 1_600);
        Guid suggestion = await home.Month.SuggestAsync("Water", "Plan for Water");
        Guid trigger = await home.Month.ExpectAsync("Tenant moves in", 6);

        IHtmlDocument page = await home.PageAsync("/?all=true");

        await ItShouldShow("See the line", $"line-{home.Month.LineOf("Fuel")}", "Fuel");
        await ItShouldShow("See suggestion", $"proposal-{suggestion}", "Plan for Water");
        await ItShouldShow("Move the date", $"trigger-{trigger}", "Tenant moves in");

        async Task ItShouldShow(string button, string id, string name)
        {
            string url = Button(page, button).GetAttribute("href")!;
            url.ShouldEndWith($"#{id}");
            IHtmlDocument budget = await home.PageAsync(url);
            budget.GetElementById(id).ShouldNotBeNull().TextContent.ShouldContain(name);
            if (button == "See the line")
            {
                budget.ByTestId("budget-payments-row").GetAttribute("data-month-open").ShouldBe("7");
            }
        }
    }

    [Test]
    public async Task DismissAsksFirstAndOnlyAProblemsFirstButtonStandsOut()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        await home.Month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await home.Month.PayAsync("Fuel", 1_600);
        Guid suggestion = await home.Month.SuggestAsync("Fuel", "Drive less");

        IHtmlDocument page = await home.PageAsync("/");

        Button(page, "Dismiss").ShouldSatisfyAllConditions(
            button => button.GetAttribute("hx-delete").ShouldBe($"/budgets/{home.Year}/proposals/{suggestion}"),
            button => button.GetAttribute("hx-confirm").ShouldBe("Dismiss Drive less and the changes in it? The plan stays as it is."),
            button => button.GetAttribute("hx-swap").ShouldBe("none"),
            button => button.GetAttribute("data-variant").ShouldBe("secondary"));
        Button(page, "See suggestion").GetAttribute("data-variant").ShouldBe("primary");
    }

    [Test]
    public async Task AMembersViewShowsTheHouseholdsTasks()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        await home.Month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await home.Month.PayAsync("Fuel", 1_600);

        IHtmlDocument household = await home.PageAsync("/");
        IHtmlDocument ben = await home.PageAsync($"/?view={home.Month.Ben}");

        Figure(ben).ShouldNotBe(Figure(household));
        Panel(ben).ShouldBe(Panel(household));

        static string Figure(IHtmlDocument page) => page.ByTestId("home-expected-net").TextContent;
        static string Panel(IHtmlDocument page) => page.ByTestId("mnl-task-panel-open").QuerySelector("h3")!.TextContent;
    }

    [Test]
    public async Task ASuggestionSomeoneElseDismissedSaysSoAndReloadsTheTasks()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        await home.Month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        Guid suggestion = await home.Month.SuggestAsync("Fuel", "Drive less");
        IHtmlDocument page = await home.PageAsync("/?all=true");
        await DismissAsync(home, suggestion);

        HttpResponseMessage late = await home.Client.HtmxAsync(HttpMethod.Delete, Button(page, "Dismiss").GetAttribute("hx-delete")!);

        late.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        late.Triggers().ShouldContain("budget-changed");
        late.Triggers().ShouldContain("error");
        IElement region = page.ByTestId("home-region");
        region.GetAttribute("hx-trigger").ShouldBe("budget-changed from:body");
        region.GetAttribute("hx-get").ShouldBe("/?all=true");
        (await TasksAsync(home)).ShouldBeEmpty();
    }

    [Test]
    public async Task ItHappenedIsRefusedWhileAProposalIsWorkedOn()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        await home.Month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        Guid proposal = await home.Month.SuggestAsync("Fuel", "Drive less");
        await home.Month.ExpectAsync("Tenant moves in", 6);
        (await home.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{home.Year}/proposals/{proposal}/work")).EnsureSuccessStatusCode();
        string[] before = await TasksAsync(home);

        HttpResponseMessage refused = await home.Client.HtmxAsync(HttpMethod.Post, Button(await home.PageAsync("/?all=true"), "It happened").GetAttribute("hx-post")!);

        refused.Triggers().ShouldContain("Stop working on Drive less first.");
        refused.Triggers().ShouldNotContain("budget-changed");
        (await TasksAsync(home)).ShouldBe(before);
    }

    [Test]
    public async Task TheTasksTitleTakesFocusOnlyWhenHomeReloadsAfterATaskWasDone()
    {
        await using HomeHousehold home = await HomeHousehold.StartAsync(fixture);
        using HttpRequestMessage reload = new(HttpMethod.Get, "/");
        reload.Headers.Add("HX-Request", "true");
        reload.Headers.Add("HX-Trigger", "home-region");

        IHtmlDocument reloaded = await (await home.Client.SendAsync(reload, TestContext.Current!.Execution.CancellationToken)).DocumentAsync();

        reloaded.ByTestId("mnl-task-panel-title").HasAttribute("autofocus").ShouldBeTrue();
        (await home.PageAsync("/")).ByTestId("mnl-task-panel-title").HasAttribute("autofocus").ShouldBeFalse();
    }

    private static async Task DismissAsync(HomeHousehold home, Guid suggestion) =>
        (await home.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{home.Year}/proposals/{suggestion}")).Triggers().ShouldContain("Dismissed");

    private static IElement Button(IHtmlDocument page, string text) =>
        page.QuerySelectorAll("[data-testid='home-task-action']").Single(button => button.TextContent.Trim() == text);

    // Every task as its level and title, whether Home shows one or lists them all
    private static async Task<string[]> TasksAsync(HomeHousehold home)
    {
        IHtmlDocument page = await home.PageAsync("/?all=true");
        return [.. page.QuerySelectorAll("[data-testid='mnl-task-panel-row'], [data-testid='mnl-task-panel-open']").Select(task =>
            $"{task.QuerySelector(".mnl-task-panel__level")!.TextContent}: {task.QuerySelector("h3")!.TextContent}")];
    }
}
