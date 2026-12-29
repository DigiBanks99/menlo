using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using System.Net;

namespace Menlo.Api.Tests.Ui.Settings;

/// <summary>
/// The history of a global variable over HTTP, on 15 July 2027: reading it, correcting a value and removing one.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class GlobalVariableHistoryTests(PostgresApiFixture fixture) : TestFixture
{
    private const string PageUrl = "/settings/global-variables";
    private const string HistoryUrl = $"{PageUrl}?history=interest-rate";

    private static readonly DateTimeOffset MidJuly = new(2027, 7, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);
    private static readonly DateOnly September = new(2027, 9, 1);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private async Task<PostgresTestWebApplicationFactory> StartAsync(DateTimeOffset? now = null)
    {
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "true" }, now ?? MidJuly, useRealStampFactories: true);
        await GlobalVariablesInTests.ClearAsync(factory.Services);
        return factory;
    }

    private static async Task<IHtmlDocument> OpenAsync(HttpClient client, string url) =>
        await (await client.HtmxAsync(HttpMethod.Get, url)).DocumentAsync();

    private static async Task<string> VersionAsync(HttpClient client, Guid id) =>
        (await OpenAsync(client, $"{PageUrl}/values/{id}/edit")).QuerySelector("input[name='version']")!.GetAttribute("value")!;

    private static Task<HttpResponseMessage> CorrectAsync(HttpClient client, Guid id, string version, string percent, string countsFrom) =>
        client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/values/{id}", new Dictionary<string, string>
        {
            ["version"] = version,
            ["percent"] = percent,
            ["countsFrom"] = countsFrom
        });

    private static Task<HttpResponseMessage> RemoveAsync(HttpClient client, Guid id, string version) =>
        client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/values/{id}/remove", new Dictionary<string, string> { ["version"] = version });

    private static string[] Rows(IParentNode page) =>
    [
        .. page.QuerySelectorAll("[data-testid='global-variable-history-row']").Select(row => string.Join(
            " | ",
            row.ByTestId("history-from").TextContent,
            row.ByTestId("history-value").TextContent,
            row.FindByTestId("history-state")?.TextContent.Trim() ?? "-"))
    ];

    [Test]
    public async Task TheHistoryListsEveryValueAndSaysWhichCountsNowAndWhichIsComing()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = factory.CreateClient();
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, January);
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.25m, June);
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10m, September);

        IHtmlDocument closed = await OpenAsync(client, PageUrl);
        IHtmlDocument open = await OpenAsync(client, HistoryUrl);

        closed.FindByTestId("global-variable-history").ShouldBeNull();
        closed.ByTestId("global-variable-history-toggle").GetAttribute("href").ShouldBe(HistoryUrl);
        closed.ByTestId("global-variable-history-toggle").GetAttribute("aria-expanded").ShouldBe("false");
        closed.ByTestId("global-variable-inflation-rate").FindByTestId("global-variable-history-toggle").ShouldBeNull();
        open.ByTestId("global-variable-history-toggle").GetAttribute("href").ShouldBe(PageUrl);
        open.ByTestId("global-variable-history-toggle").GetAttribute("aria-expanded").ShouldBe("true");
        Rows(open).ShouldBe(
        [
            "From 1 September 2027 | 10.00% | Coming",
            "From 1 June 2027 | 10.25% | Now",
            "From 1 January 2027 | 10.50% | -"
        ]);
        open.ByTestId("history-changed").TextContent.ShouldBe("Changed by someone on 15 July 2027");
        open.ByTestId("history-edit").GetAttribute("aria-label").ShouldBe("Edit 10.00% from 1 September 2027");
    }

    [Test]
    public async Task NothingSaysNowWhenEveryValueIsComing()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = factory.CreateClient();
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10m, September);

        Rows(await OpenAsync(client, HistoryUrl)).ShouldBe(["From 1 September 2027 | 10.00% | Coming"]);
    }

    [Test]
    public async Task ACorrectedValueTakesItsPlaceAndSaysWhoChangedIt()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, January);

        IHtmlDocument form = await OpenAsync(client, $"{PageUrl}/values/{id}/edit");
        HttpResponseMessage response = await CorrectAsync(client, id, await VersionAsync(client, id), "10,75", "2027-02-01");
        IHtmlDocument section = await response.DocumentAsync();

        form.ByTestId("global-variable-percent").GetAttribute("value").ShouldBe("10.5");
        form.ByTestId("global-variable-counts-from").GetAttribute("value").ShouldBe("2027-01-01");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Triggers().ShouldContain("Interest rate corrected: 10.75% from 1 February 2027.");
        Rows(section).ShouldBe(["From 1 February 2027 | 10.75% | Now"]);
        section.ByTestId("history-changed").TextContent.ShouldBe($"Changed by {TestAuthHandler.DefaultName} on 15 July 2027");
    }

    [Test]
    [Arguments("101", "2027-01-01", "percent", "Enter a percentage from 0 to 100, with at most two decimals.")]
    [Arguments("ten", "2027-01-01", "percent", "Enter a percentage, such as 10.25.")]
    [Arguments("10", "", "countsFrom", "Choose the date it counts from.")]
    [Arguments("10", "2027-06-01", "countsFrom", "There is already a value from 1 June 2027. Choose another date.")]
    public async Task ACorrectionFollowsTheRulesOfANewValue(string percent, string countsFrom, string field, string message)
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, January);
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.25m, June);

        HttpResponseMessage response = await CorrectAsync(client, id, await VersionAsync(client, id), percent, countsFrom);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await response.DocumentAsync()).ByTestId($"error-{field}").TextContent.ShouldBe(message);
        Rows(await OpenAsync(client, HistoryUrl))[1].ShouldBe("From 1 January 2027 | 10.50% | -");
    }

    [Test]
    public async Task ItAsksBeforeARemovalAndSaysWhatCountsAfterwards()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid january = await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, January);
        (await QuestionAsync(january)).ShouldBe("Remove 10.50% from 1 January 2027? It is the only value, so there will be none.");
        Guid june = await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.25m, June);

        (await QuestionAsync(june)).ShouldBe("Remove 10.25% from 1 June 2027? From then on, 10.50% counts again.");
        (await QuestionAsync(january)).ShouldBe("Remove 10.50% from 1 January 2027? Before 1 June 2027 there will be no value.");

        HttpResponseMessage response = await RemoveAsync(client, june, await VersionAsync(client, june));
        IHtmlDocument section = await response.DocumentAsync();

        response.Triggers().ShouldContain("Interest rate of 10.25% removed.");
        Rows(section).ShouldBe(["From 1 January 2027 | 10.50% | Now"]);
        section.ByTestId("global-variable-name").HasAttribute("autofocus").ShouldBeTrue();

        IHtmlDocument empty = await (await RemoveAsync(client, january, await VersionAsync(client, january))).DocumentAsync();
        empty.ByTestId("global-variable-interest-rate").ByTestId("global-variable-none").TextContent.ShouldBe("No value yet");
        empty.FindByTestId("global-variable-history").ShouldBeNull();

        async Task<string> QuestionAsync(Guid id)
        {
            IHtmlDocument question = await OpenAsync(client, $"{PageUrl}/values/{id}/edit?remove=true");
            return $"{question.ByTestId("global-variable-remove-question").TextContent} {question.ByTestId("global-variable-remove-afterwards").TextContent}";
        }
    }

    [Test]
    public async Task AValueSomeoneElseChangedIsShownInsteadOfOverwritten()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, January);
        string old = await VersionAsync(client, id);
        await CorrectAsync(client, id, old, "11", "2027-01-01");

        HttpResponseMessage correction = await CorrectAsync(client, id, old, "12", "2027-01-01");
        IHtmlDocument form = await correction.DocumentAsync();
        HttpResponseMessage removal = await RemoveAsync(client, id, old);
        IHtmlDocument question = await removal.DocumentAsync();

        correction.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("global-variable-problem").TextContent.ShouldContain("Someone else changed this value.");
        form.ByTestId("global-variable-percent").GetAttribute("value").ShouldBe("11");
        removal.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        question.ByTestId("global-variable-problem").TextContent.ShouldContain("Someone else changed this value.");
        question.ByTestId("global-variable-remove-question").TextContent.ShouldBe("Remove 11.00% from 1 January 2027?");
        Rows(await OpenAsync(client, HistoryUrl)).ShouldBe(["From 1 January 2027 | 11.00% | Now"]);

        // What came back carries the new version, so it can be saved
        string latest = form.QuerySelector("input[name='version']")!.GetAttribute("value")!;
        (await CorrectAsync(client, id, latest, "12", "2027-01-01")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task AValueThatIsGoneIsntFoundAndAToastSaysSo()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid unknown = Guid.NewGuid();

        HttpResponseMessage[] responses =
        [
            await client.HtmxAsync(HttpMethod.Get, $"{PageUrl}/values/{unknown}/edit"),
            await CorrectAsync(client, unknown, "1", "10", "2027-01-01"),
            await RemoveAsync(client, unknown, "1")
        ];

        foreach (HttpResponseMessage response in responses)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            response.Triggers().ShouldContain("exist any more");
        }
    }

    [Test]
    public async Task SomeoneWhoCanOnlyViewSeesTheHistoryWithoutButtons()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        Guid id = await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, January);
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(now: MidJuly, role: "Menlo.Reader");
        using HttpClient client = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await OpenAsync(client, HistoryUrl);

        Rows(page).ShouldBe(["From 1 January 2027 | 10.50% | Now"]);
        page.ByTestId("global-variables").QuerySelectorAll("button").ShouldBeEmpty();
        (await client.HtmxAsync(HttpMethod.Get, $"{PageUrl}/values/{id}/edit")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CorrectAsync(client, id, "1", "9", "2027-01-01")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await RemoveAsync(client, id, "1")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        Rows(await OpenAsync(client, HistoryUrl)).ShouldBe(["From 1 January 2027 | 10.50% | Now"]);
    }

    [Test]
    public async Task CorrectingAndRemovingLeaveTheBudgetAsItWasFrozenMonthsIncluded()
    {
        int year = TestYears.Next();
        await using (PostgresTestWebApplicationFactory start = await StartAsync(new DateTimeOffset(year, 1, 15, 10, 0, 0, TimeSpan.Zero)))
        {
            HomeMonth budget = await HomeMonth.CreateAsync(start.Services, year, 1);
            await budget.PlanAsync("Home", "Bond", LineDirection.Expense, 12_000m);
        }

        // By July the first six months are frozen
        await using PostgresTestWebApplicationFactory factory = await StartAsync(new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, new DateOnly(year, 1, 1));
        string budgetBefore = await client.GetStringAsync($"/api/budgets/{year}", Cancellation);
        string planBefore = await client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);
        planBefore.ShouldContain("12000");

        (await CorrectAsync(client, id, await VersionAsync(client, id), "9", $"{year}-02-01")).EnsureSuccessStatusCode();
        await ItShouldBeTheSameBudget();
        (await RemoveAsync(client, id, await VersionAsync(client, id))).EnsureSuccessStatusCode();
        await ItShouldBeTheSameBudget();

        async Task ItShouldBeTheSameBudget()
        {
            (await client.GetStringAsync($"/api/budgets/{year}", Cancellation)).ShouldBe(budgetBefore);
            (await client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation)).ShouldBe(planBefore);
        }
    }
}
