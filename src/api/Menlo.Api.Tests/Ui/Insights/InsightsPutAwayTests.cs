using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Insights;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace Menlo.Api.Tests.Ui.Insights;

/// <summary>
/// Putting a story away for the household and bringing it back, and the link to a suggestion, on copies of the made-up
/// household in October 2028.
/// </summary>
[ClassDataSource<InsightsFixture>(Shared = SharedType.PerTestSession)]
public sealed class InsightsPutAwayTests(InsightsFixture insights) : TestFixture
{
    private const string Thinking = "/insights?year=2028&tab=thinking";
    private const string PutAway = "/insights/2028/put-away?tab=thinking";
    private const string BringBack = "/insights/2028/bring-back?tab=thinking";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AStoryThatIsPutAwayIsAwayForEveryoneAndCanBeBroughtBack()
    {
        string copy = await insights.CopyAsync();
        await using PostgresTestWebApplicationFactory wilma = insights.CreateFactoryOn(copy);
        await using PostgresTestWebApplicationFactory sipho = insights.CreateFactoryOn(copy, "Sipho");
        using HttpClient hers = await wilma.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        using HttpClient his = await sipho.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string first = FirstKey(await PageAsync(hers, Thinking));

        HttpResponseMessage response = await SendAsync(hers, PutAway, first);

        ItShouldAnswerWithTheNextStoryAndAnUndo(await response.DocumentAsync());
        response.Headers.GetValues("HX-Replace-Url").ShouldBe([Thinking]);
        ItShouldBeAwayForSomeoneElse(await PageAsync(his, $"{Thinking}&all=true"));

        IHtmlDocument back = await (await SendAsync(his, $"{BringBack}&all=true", first)).DocumentAsync();
        back.FindByTestId("mnl-story-panel-away").ShouldBeNull();
        TitleOf(await PageAsync(hers, Thinking)).ShouldBe("Groceries rose faster than inflation");

        void ItShouldAnswerWithTheNextStoryAndAnUndo(IHtmlDocument region)
        {
            region.QuerySelector("nav.mnl-app-shell__nav, header").ShouldBeNull();
            TitleOf(region).ShouldBe("Member B's income is below plan");
            CountOf(region, "thinking").ShouldBe("7");
            region.ByTestId("mnl-story-panel-title").HasAttribute("autofocus").ShouldBeTrue();
            region.ByTestId("mnl-toast").TextContent.ShouldContain("Put away for everyone.");
            region.ByTestId("insights-undo").GetAttribute("hx-post").ShouldBe(BringBack);
        }

        void ItShouldBeAwayForSomeoneElse(IHtmlDocument page)
        {
            page.QuerySelectorAll("[data-testid='mnl-story-panel-row']").Length.ShouldBe(7);
            string away = Spaced(page.ByTestId("mnl-story-panel-away-row").TextContent);
            away.ShouldContain("Groceries rose faster than inflation Put away by Wilma on 10 October 2028.");
            page.QuerySelectorAll("[data-testid='insights-undo']").ShouldBeEmpty();
        }
    }

    [Test]
    public async Task SendingEitherTwiceChangesNothingMore()
    {
        string copy = await insights.CopyAsync();
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(copy);
        await using PostgresTestWebApplicationFactory other = insights.CreateFactoryOn(copy, "Sipho");
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        using HttpClient his = await other.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string first = FirstKey(await PageAsync(client, Thinking));

        await SendAsync(client, PutAway, first);
        PutAwayInsight once = (await KeptAsync(factory)).ShouldHaveSingleItem();
        await SendAsync(his, PutAway, first);
        PutAwayInsight twice = (await KeptAsync(factory)).ShouldHaveSingleItem();

        twice.Id.ShouldBe(once.Id);
        twice.PutAwayBy.ShouldBe(once.PutAwayBy);

        await SendAsync(client, BringBack, first);
        HttpResponseMessage again = await SendAsync(client, BringBack, first);

        (await KeptAsync(factory)).ShouldBeEmpty();
        TitleOf(await again.DocumentAsync()).ShouldBe("Groceries rose faster than inflation");
        again.Triggers().ShouldBeEmpty();
    }

    [Test]
    public async Task AStoryThatGrewShowsAgainAndIsPutAwayWithItsNewEffect()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string first = FirstKey(await PageAsync(client, Thinking));
        await SendAsync(client, PutAway, first);
        await WithAsync<IInsightsContext, int>(factory, async context =>
        {
            (await context.PutAwayInsights.SingleAsync(Cancellation)).PutAwayAgain(5_000m);
            return await context.SaveChangesAsync(Cancellation);
        });

        TitleOf(await PageAsync(client, Thinking)).ShouldBe("Groceries rose faster than inflation");
        await SendAsync(client, PutAway, first);

        TitleOf(await PageAsync(client, Thinking)).ShouldNotBe("Groceries rose faster than inflation");
        PutAwayInsight kept = (await KeptAsync(factory)).ShouldHaveSingleItem();
        Math.Round(kept.Effect).ShouldBe(10_098m);
    }

    [Test]
    [Arguments("/insights/2028/put-away?tab=thinking", "nothing")]
    [Arguments("/insights/2028/bring-back?tab=thinking", "nothing")]
    [Arguments("/insights/2028/put-away?tab=thinking", null)]
    [Arguments("/insights/2027/put-away?tab=thinking", "Food")]
    public async Task AStoryThatIsNotThereChangesNothing(string url, string? key)
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await SendAsync(client, url, key);

        response.Triggers().ShouldContain("This has changed since you opened it.");
        (await response.DocumentAsync()).ByTestId("insights-panel").ShouldNotBeNull();
        (await KeptAsync(factory)).ShouldBeEmpty();
    }

    [Test]
    public async Task WhatGoesWellHasNoButtonAndCanNotBePutAway()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        (await PageAsync(client, "/insights?year=2028&tab=well")).FindByTestId("insights-got-it").ShouldBeNull();
        (await PageAsync(client, "/insights?year=2028&tab=well&all=true")).FindByTestId("insights-got-it").ShouldBeNull();
    }

    [Test]
    public async Task AYearWithoutACoveredMonthGoesToThePage()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await SendAsync(client, "/insights/1999/put-away", "Food");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues("HX-Location").Single().ShouldContain("/insights");
    }

    [Test]
    public async Task ATabWhoseLastStoryWasPutAwaySaysSoAndLinksToIt()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        const string Watching = "/insights?year=2026&tab=watching";
        string only = FirstKey(await PageAsync(client, Watching));

        IHtmlDocument region = await (await SendAsync(client, "/insights/2026/put-away?tab=watching", only)).DocumentAsync();

        Spaced(region.ByTestId("mnl-story-panel-empty").TextContent).ShouldBe("Nothing left hereThe only story was put away.See what was put away");
        CountOf(region, "watching").ShouldBe("0");
        string all = region.ByTestId("mnl-story-panel-switch").GetAttribute("href").ShouldNotBeNull();
        IHtmlDocument list = await PageAsync(client, all);
        list.QuerySelectorAll("[data-testid='insights-bring-back']").ShouldHaveSingleItem();
        list.ByTestId("mnl-story-panel-switch").GetAttribute("href").ShouldBe(Watching);
        TitleOf(await PageAsync(client, "/insights?year=2026")).ShouldBe("Fuel was better than plan");
    }

    [Test]
    public async Task WithoutHtmxItGoesBackToThePage()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }, Cancellation);
        string first = FirstKey(await PageAsync(client, Thinking));

        HttpResponseMessage response = await client.PostAsync(PutAway, FormOf(first), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().ToString().ShouldBe(Thinking);
        (await KeptAsync(factory)).ShouldHaveSingleItem();
    }

    [Test]
    public async Task SomeoneWithoutABudgetRoleIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory(role: "Menlo.Other");
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        (await SendAsync(client, PutAway, "Food")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(client, BringBack, "Food")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task AStoryLinksToTheNewestSuggestionForOneOfItsLinesUntilItIsDismissed()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await PageAsync(client, Thinking)).FindByTestId("mnl-story-panel-link").ShouldBeNull();
        HouseholdHistory history = await WithAsync<HouseholdHistoryQuery, HouseholdHistory>(factory, query => query.ReadAsync(Cancellation));
        Guid takeAways = history.Years[^1].Lines.Single(line => line.Name == "Take-aways").Id.Value;

        Guid suggestion = (await WithAsync<BudgetProposalHandlers, SuggestionResultDto>(factory, async handlers => (await handlers.SuggestAsync(
            2028,
            new SuggestRequest(takeAways, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Plan for Take-aways", "They cost more."),
            Cancellation)).Value)).Proposal!.Id;

        IHtmlDocument page = await PageAsync(client, Thinking);
        page.ByTestId("mnl-story-panel-link").TextContent.ShouldBe("There is a suggestion for this line");
        page.ByTestId("mnl-story-panel-link").GetAttribute("href").ShouldNotBeNull().ShouldContain(suggestion.ToString());
        (await PageAsync(client, $"{Thinking}&item=2")).FindByTestId("mnl-story-panel-link").ShouldBeNull();

        (await client.DeleteAsync($"/api/budgets/2028/proposals/{suggestion}", Cancellation)).EnsureSuccessStatusCode();
        (await PageAsync(client, Thinking)).FindByTestId("mnl-story-panel-link").ShouldBeNull();
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string url, string? key) =>
        client.HtmxAsync(HttpMethod.Post, url, key is null ? [] : [new("key", key)]);

    private static FormUrlEncodedContent FormOf(string key) => new([new("key", key)]);

    private static async Task<IHtmlDocument> PageAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    private static Task<List<PutAwayInsight>> KeptAsync(PostgresTestWebApplicationFactory factory) =>
        WithAsync<IInsightsContext, List<PutAwayInsight>>(factory, context => context.PutAwayInsights.AsNoTracking().ToListAsync(Cancellation));

    private static async Task<TResult> WithAsync<TService, TResult>(PostgresTestWebApplicationFactory factory, Func<TService, Task<TResult>> act)
        where TService : notnull
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static string FirstKey(IHtmlDocument page) =>
        page.QuerySelector("[data-testid='mnl-story-panel-open'] input[name='key']")!.GetAttribute("value").ShouldNotBeNull();

    private static string TitleOf(IHtmlDocument page) => page.QuerySelector("[data-testid='mnl-story-panel-open'] h3")!.TextContent;

    private static string CountOf(IHtmlDocument page, string tab) =>
        page.QuerySelector($"#insights-panel-tab-{tab} .mnl-story-panel__tab-count")!.TextContent;

    private static string Spaced(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
