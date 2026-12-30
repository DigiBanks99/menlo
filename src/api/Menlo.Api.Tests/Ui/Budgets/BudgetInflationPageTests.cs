using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The lines that follow inflation on the year copy page and in the Adjust panel, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed partial class BudgetInflationPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheCopyPageListsTheLinesByCategoryWithWhatTheyGoUpTo()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await household.FollowAsync(household.Groceries);

        IElement part = (await PageAsync(household, $"/budgets/{household.Year}/copy")).ByTestId("budget-copy-inflation");

        Text(part.ByTestId("budget-copy-inflation-text")).ShouldBe(
            $"Inflation on 1 January {household.Year + 1} is 5%. Tick the costs you can only guess at. If you know the new amount, leave it and type it later.");
        part.QuerySelectorAll("[data-testid='budget-copy-inflation-note']").Select(Text)
            .ShouldBe([$"A line you tick leaves its own yearly changes behind in {household.Year}."]);
        part.QuerySelectorAll("h3").Select(Text).ShouldBe(["Car", "Food"]);
        part.QuerySelectorAll("[data-testid='budget-copy-inflation-line']").Select(Text).ShouldBe(
        [
            "Car service R 6 500.00 a year →to R 6 825.00",
            "Insurance R 1 272.00 a month →to R 1 335.60 Now +6% every year",
            "Groceries R 6 000.00 a month →to R 6 300.00"
        ]);
        part.QuerySelectorAll<IHtmlInputElement>("[data-testid='budget-copy-follows']").Select(c => (c.Name, c.Value, c.IsChecked)).ShouldBe(
        [
            ("follows", household.Service.ToString(), false),
            ("follows", household.Insurance.ToString(), false),
            ("follows", household.Groceries.ToString(), true)
        ]);
        part.FindByTestId("budget-copy-inflation-settings").ShouldBeNull();
    }

    [Test]
    public async Task TheCopyPageSaysThatATriggerCanStillChangeTheAmounts()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        (await household.Client.PostAsJsonAsync($"/api/budgets/{household.Year}/triggers", new AddTriggerRequest("New school", 8), Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await PageAsync(household, $"/budgets/{household.Year}/copy");

        page.QuerySelectorAll("[data-testid='budget-copy-inflation-note']").Select(Text).First()
            .ShouldBe("These amounts can still change if you tick a trigger above.");
    }

    [Test]
    public async Task WithoutAFigureTheCopyPageLinksToSettingsAndTheLinesCanStillBeTicked()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: null);

        IElement part = (await PageAsync(household, $"/budgets/{household.Year}/copy")).ByTestId("budget-copy-inflation");
        Text(part.ByTestId("budget-copy-inflation-text")).ShouldBe("There is no inflation figure, so these lines are copied as they are. Enter it in Settings");
        part.ByTestId("budget-copy-inflation-settings").GetAttribute("href").ShouldBe("/settings/global-variables");
        part.QuerySelectorAll("[data-testid='budget-copy-inflation-amount']").Select(Text).ShouldContain("R 6 000.00 a month");

        (await household.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{household.Year}/copy", [new("follows", household.Groceries.ToString())]))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await household.LineAsync(household.Year + 1, "Groceries")).Months.ShouldAllBe(amount => amount == 6000m);
        (await household.ChecklistAsync(household.Year + 1)).InflationLines.Where(l => l.Follows).Select(l => l.Name).ShouldBe(["Groceries"]);
    }

    [Test]
    public async Task ConfirmingRaisesTheTickedLinesAndKeepsTheChoiceOnBothYears()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await household.FollowAsync(household.Insurance);

        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{household.Year}/copy",
            [new("keep", household.Service.ToString()), new("follows", household.Service.ToString()), new("follows", household.Groceries.ToString())]);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await household.LineAsync(household.Year + 1, "Groceries")).Months.ShouldAllBe(amount => amount == 6300m);
        (await household.LineAsync(household.Year + 1, "Car service")).Total.ShouldBe(6825m);
        (await household.LineAsync(household.Year + 1, "Insurance")).Months[0].ShouldBe(1272m);
        foreach (int year in new[] { household.Year, household.Year + 1 })
        {
            (await household.ChecklistAsync(year)).InflationLines.Where(l => l.Follows).Select(l => l.Name).ShouldBe(["Car service", "Groceries"]);
        }
    }

    [Test]
    public async Task TheAdjustPanelTurnsFollowingOnAndOffAndNoAmountOfThisYearChanges()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        string url = $"/budgets/{household.Year}/lines/{household.Insurance}/adjust";
        PlanLineDto before = await household.LineAsync(household.Year, "Insurance");

        IHtmlDocument panel = await FragmentAsync(household, url);
        Text(panel.ByTestId("adjust-action-inflation")).ShouldBe("Follows inflation");
        panel.FindByTestId("budget-adjust-inflation").ShouldBeNull();
        IHtmlDocument form = await FragmentAsync(household, $"{url}/inflation");
        ((IHtmlInputElement)form.ByTestId("adjust-inflation-follows")).IsChecked.ShouldBeFalse();
        Text(form.ByTestId("adjust-inflation-hint")).ShouldBe("Goes up every January. Nothing changes this year.");
        Text(form.ByTestId("adjust-inflation-yearly")).ShouldBe(
            $"Its own yearly changes stay in {household.Year} and don't carry to next year while it follows inflation.");

        HttpResponseMessage on = await household.Client.HtmxAsync(HttpMethod.Post, $"{url}/inflation", [new("follows", "true")]);

        on.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(on).ShouldBe("Insurance follows inflation.");
        Text((await FragmentAsync(household, url)).ByTestId("budget-adjust-follows")).ShouldBe("Follows inflation: it goes up every January.");
        ((IHtmlInputElement)(await FragmentAsync(household, $"{url}/inflation")).ByTestId("adjust-inflation-follows")).IsChecked.ShouldBeTrue();
        PlanLineDto after = await household.LineAsync(household.Year, "Insurance");
        after.Months.ShouldBe(before.Months);
        after.YearlyChanges.ShouldNotBeNull().ShouldHaveSingleItem();

        HttpResponseMessage off = await household.Client.HtmxAsync(HttpMethod.Post, $"{url}/inflation", []);

        Toast(off).ShouldBe("Insurance doesn't follow inflation.");
        (await household.ChecklistAsync()).InflationLines.ShouldAllBe(l => !l.Follows);
    }

    [Test]
    public async Task TheAdjustPanelShowsWhereARaisedAmountComesFrom()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        (await household.CopyAsync(household.Groceries, household.Service)).EnsureSuccessStatusCode();
        int next = household.Year + 1;

        (await RisesAsync("Groceries")).ShouldBe([$"January {next}: R 6 300.00, from R 6 000.00 and 5% inflation"]);
        (await RisesAsync("Car service")).ShouldBe(
        [
            $"March {next}: R 4 200.00, from R 4 000.00 and 5% inflation",
            $"September {next}: R 2 625.00, from R 2 500.00 and 5% inflation"
        ]);
        (await RisesAsync("Insurance")).ShouldBeEmpty();

        async Task<string[]> RisesAsync(string name)
        {
            PlanLineDto line = await household.LineAsync(next, name);
            IHtmlDocument panel = await FragmentAsync(household, $"/budgets/{next}/lines/{line.Id}/adjust");
            return [.. panel.QuerySelectorAll("[data-testid='budget-adjust-rise']").Select(Text)];
        }
    }

    [Test]
    public async Task TheYearlyFormSaysThatTheLineStopsFollowing()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        string url = $"/budgets/{household.Year}/lines/{household.Groceries}/adjust/yearly";
        (await FragmentAsync(household, url)).FindByTestId("adjust-yearly-inflation").ShouldBeNull();

        await household.FollowAsync(household.Groceries);

        Text((await FragmentAsync(household, url)).ByTestId("adjust-yearly-inflation"))
            .ShouldBe("This line follows inflation. With a yearly change it stops following it, from next year.");
    }

    [Test]
    public async Task WhileAProposalIsWorkedOnFollowingInflationIsRefused()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        ProposalDto proposal = (await (await household.Client.PostAsJsonAsync(
            $"/api/budgets/{household.Year}/proposals", new { name = "Ideas" }, Cancellation)).Content.ReadFromJsonAsync<ProposalDto>(Cancellation))!;
        (await household.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{household.Year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();

        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{household.Year}/lines/{household.Groceries}/adjust/inflation", [new("follows", "true")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        IHtmlDocument form = await response.DocumentAsync();
        Text(form.ByTestId("budget-adjust-form-error"))
            .ShouldBe("Following inflation can't go into a proposal. Stop working on Ideas to save it to the plan.");
        ((IHtmlInputElement)form.ByTestId("adjust-inflation-follows")).IsChecked.ShouldBeTrue();
        (await household.ChecklistAsync()).InflationLines.ShouldAllBe(l => !l.Follows);
    }

    [Test]
    public async Task ALineThatIsWorkedOutIsNotOfferedAndIsRefused()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        LineDto tithe = await household.AddLineAsync(household.Food, "Tithe", LineType.Fixed);
        (await household.Client.PatchAsJsonAsync(
            $"/api/budgets/{household.Year}/lines/{tithe.Id}",
            new { percentage = new { rate = 10m, baseLineId = household.Groceries } },
            Cancellation)).EnsureSuccessStatusCode();
        string url = $"/budgets/{household.Year}/lines/{tithe.Id}/adjust";

        HttpResponseMessage response = await household.Client.HtmxAsync(HttpMethod.Post, $"{url}/inflation", [new("follows", "true")]);

        (await FragmentAsync(household, url)).FindByTestId("adjust-action-inflation").ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        Text((await response.DocumentAsync()).ByTestId("budget-adjust-form-error"))
            .ShouldBe("Menlo works out this line's amount, so it can't follow inflation.");
    }

    [Test]
    public async Task ALineThatIsGoneClosesThePanel()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        string url = $"/budgets/{household.Year}/lines/{Guid.NewGuid()}/adjust/inflation";

        HttpResponseMessage[] responses =
        [
            await household.Client.HtmxAsync(HttpMethod.Get, url),
            await household.Client.HtmxAsync(HttpMethod.Post, url, [new("follows", "true")])
        ];
        foreach (HttpResponseMessage response in responses)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            response.Triggers().ShouldContain("mnl:close-panel");
        }
    }

    [Test]
    public async Task SomeoneWhoCanOnlyViewIsRefusedAndNotOfferedIt()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await household.FollowAsync(household.Groceries);
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "true" },
            new DateTimeOffset(household.Year, 1, 10, 10, 0, 0, TimeSpan.Zero),
            role: "Menlo.Reader");
        using HttpClient reader = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string url = $"/budgets/{household.Year}/lines/{household.Groceries}/adjust";

        IHtmlDocument panel = await (await reader.HtmxAsync(HttpMethod.Get, url)).DocumentAsync();

        panel.FindByTestId("adjust-action-inflation").ShouldBeNull();
        panel.FindByTestId("budget-adjust-follows").ShouldNotBeNull();
        (await reader.HtmxAsync(HttpMethod.Get, $"{url}/inflation")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await reader.HtmxAsync(HttpMethod.Post, $"{url}/inflation", [])).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await household.ChecklistAsync()).InflationLines.Single(l => l.Name == "Groceries").Follows.ShouldBeTrue();
    }

    private static async Task<IHtmlDocument> PageAsync(InflationHousehold household, string url) =>
        await (await household.Client.GetAsync(url, Cancellation)).DocumentAsync();

    private static async Task<IHtmlDocument> FragmentAsync(InflationHousehold household, string url) =>
        await (await household.Client.HtmxAsync(HttpMethod.Get, url)).DocumentAsync();

    private static string Toast(HttpResponseMessage response) =>
        JsonDocument.Parse(response.Triggers()).RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!;

    private static string Text(IElement element) => Spaces().Replace(element.TextContent, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
