using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Insights;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Ui;
using Menlo.Application.Common;
using Menlo.Application.Insights;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Lib.Insights.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using System.ClientModel.Primitives;

namespace Menlo.Api.Tests.Insights;

/// <summary>
/// The stories that the model writes in a run of Insights, on copies of the made-up household on 10 October 2028.
/// </summary>
[ClassDataSource<InsightsFixture>(Shared = SharedType.PerTestSession)]
public sealed class StoryTextsTests(InsightsFixture insights) : TestFixture
{
    private const string Thinking = "/insights?year=2028&tab=thinking";
    private const string Watching = "/insights?year=2028&tab=watching";
    private const string Simple = "Groceries rose faster than inflation";

    private static readonly DateOnly Tonight = new(2028, 10, 11);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AGoodTextShowsWithTheFiguresOfTheRules()
    {
        StoryModel model = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        IHtmlDocument before = await PageAsync(client, Thinking);

        await WorkOutAsync(factory, 2028);

        IHtmlDocument after = await PageAsync(client, Thinking);
        TitleOf(before).ShouldBe(Simple);
        TitleOf(after).ShouldBe(StoryModel.GoodTitle);
        foreach (string part in new[] { "mnl-story-panel-effect", "mnl-story-panel-parts", "mnl-story-panel-others" })
        {
            after.ByTestId(part).TextContent.ShouldBe(before.ByTestId(part).TextContent);
        }

        after.ByTestId("mnl-story-panel-meaning").TextContent.ShouldContain("It changes what is left.");
        after.ByTestId("mnl-story-panel-reasons").TextContent.ShouldContain("Possible reasons");
        after.ByTestId("mnl-story-panel-reasons").TextContent.ShouldContain("Prices may be behind it");
        after.ByTestId("mnl-story-panel-options").TextContent.ShouldContain("Looking at it together");
        before.FindByTestId("mnl-story-panel-reasons").ShouldBeNull();

        YearResult result = await ResultAsync(factory, 2028);
        result.Stories.ShouldAllBe(story => story.IsOnPlan == (story.TextHash == null));
        model.Stories.Count.ShouldBe(result.Stories.Count(story => !story.IsOnPlan));
        model.Noticing.Count.ShouldBe(1);
    }

    [Test]
    public async Task ABadTextIsTriedOnceMoreWithTheReasonAndThenTheSimpleSentencesShow()
    {
        StoryModel model = new() { Writes = (_, _, _) => Task.FromResult(StoryModel.Text(sentence: "It cost R 123 456 789.")) };
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        await WorkOutAsync(factory, 2028);

        TitleOf(await PageAsync(client, Thinking)).ShouldBe(Simple);
        YearResult result = await ResultAsync(factory, 2028);
        result.Stories.ShouldAllBe(story => story.TextHash == null);
        model.Stories.Count.ShouldBe(result.Stories.Count(story => !story.IsOnPlan) * 2);
        model.Stories.Count(asked => asked.IsSecondTry).ShouldBe(result.Stories.Count(story => !story.IsOnPlan));
        model.Stories.First(asked => asked.IsSecondTry).Messages[^1].ShouldContain("\"R 123 456 789\" isn't a figure of the facts.");
    }

    [Test]
    public async Task TheSecondTryShowsWhenItIsGoodAndSoDoesOneAfterAReplyThatIsNoText()
    {
        StoryModel model = new() { Writes = (asked, _, _) => Task.FromResult(asked.IsSecondTry ? StoryModel.Text() : "Sorry, I can't.") };
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model);

        await WorkOutAsync(factory, 2028);

        (await ResultAsync(factory, 2028)).Stories.Where(story => !story.IsOnPlan).ShouldAllBe(story => story.Text.Title == StoryModel.GoodTitle);
    }

    [Test]
    public async Task WithTheModelDownEveryStoryShowsAndTheNextNightTriesAgain()
    {
        StoryModel model = new() { Writes = (_, _, _) => throw new HttpRequestException("Nobody is there.") };
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string[] simple = [.. (await PageAsync(client, $"{Thinking}&all=true")).QuerySelectorAll("[data-testid='mnl-story-panel-row'] h3").Select(title => title.TextContent.Trim())];

        await NightAsync(factory, Tonight);

        (await PageAsync(client, $"{Thinking}&all=true")).QuerySelectorAll("[data-testid='mnl-story-panel-row'] h3").Select(title => title.TextContent.Trim()).ShouldBe(simple);
        (await RunsAsync(factory)).ShouldHaveSingleItem().Outcome.ShouldBe(InsightsRunOutcome.Completed);
        model.Stories.Count.ShouldBe(StoryTexts.FailuresInARow);
        model.Noticing.ShouldBeEmpty();

        model.Writes = (_, _, _) => Task.FromResult(StoryModel.Text());
        await NightAsync(factory, Tonight.AddDays(1));
        await NightAsync(factory, Tonight.AddDays(2));

        List<InsightsRun> runs = await RunsAsync(factory);
        runs.Select(run => run.Years.Count).ShouldBe([5, 5, 0]);
        (await ResultAsync(factory, 2028)).Stories.ShouldAllBe(story => story.IsOnPlan == (story.TextHash == null));
    }

    [Test]
    public async Task ARunThatRanOutOfTimeDoesNotAskAgainForWhatItHas()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2028, 10, 10, 10, 0, 0, TimeSpan.Zero));
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StoryModel model = new()
        {
            Writes = async (_, call, stopped) =>
            {
                if (call == 4)
                {
                    waiting.SetResult();
                    await Task.Delay(Timeout.Infinite, stopped);
                }

                return StoryModel.Text();
            }
        };
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model, clock: clock);
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();

        runs.StartOrJoin(2028);
        await waiting.Task.WaitAsync(Cancellation);
        clock.Advance(TimeSpan.FromHours(2));
        await runs.WhenIdleAsync().WaitAsync(Cancellation);

        // With nothing kept before it, the year has its simple sentences
        (await RunsAsync(factory)).ShouldHaveSingleItem().Outcome.ShouldBe(InsightsRunOutcome.TimedOut);
        YearResult first = await ResultAsync(factory, 2028);
        first.Stories.ShouldAllBe(story => story.TextHash == null);

        await NightAsync(factory, Tonight);

        string[] firstThree = [.. model.Stories.Take(3).Select(asked => asked.Messages[0])];
        model.Stories.Skip(4).ShouldNotContain(asked => firstThree.Contains(asked.Messages[0]));
        (await ResultAsync(factory, 2028)).Stories.ShouldAllBe(story => story.IsOnPlan == (story.TextHash == null));
    }

    [Test]
    public async Task ARunThatRanOutOfTimeWhileWritingLeavesTheLastResult()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2028, 10, 10, 10, 0, 0, TimeSpan.Zero));
        StoryModel model = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model, clock: clock);
        await WorkOutAsync(factory, 2028);
        await WithAsync<MenloDbContext, int>(factory, context => context.KeptTexts.ExecuteDeleteAsync(Cancellation));

        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Writes = async (_, _, stopped) =>
        {
            waiting.TrySetResult();
            await Task.Delay(Timeout.Infinite, stopped);
            return string.Empty;
        };
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();
        runs.StartOrJoin(2028);
        await waiting.Task.WaitAsync(Cancellation);
        clock.Advance(TimeSpan.FromHours(2));
        await runs.WhenIdleAsync().WaitAsync(Cancellation);

        (await ResultAsync(factory, 2028)).Stories.Where(story => !story.IsOnPlan).ShouldAllBe(story => story.Text.Title == StoryModel.GoodTitle);
    }

    [Test]
    public async Task WhileItIsOffTheModelIsNeverCalled()
    {
        StoryModel model = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model, isOn: null);

        await NightAsync(factory, Tonight);
        await WorkOutAsync(factory, 2028);

        model.Stories.ShouldBeEmpty();
        model.Noticing.ShouldBeEmpty();
        (await ResultAsync(factory, 2028)).Stories.ShouldAllBe(story => story.TextHash == null && !story.IsNoticed);
    }

    [Test]
    public async Task AMerchantsNameWithHtmlInItIsShownAsText()
    {
        const string Name = "<b>TOLL</b> <script>alert(1)</script>";
        StoryModel model = new()
        {
            Writes = (asked, _, _) => Task.FromResult(asked.Messages[0].Contains(Name, StringComparison.Ordinal)
                ? StoryModel.Text(title: $"You keep paying {Name}")
                : StoryModel.Text())
        };
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int renamed = await WithAsync<MenloDbContext, int>(factory, context => context.Database.ExecuteSqlAsync(
            $"UPDATE budget.payments SET note = {Name} WHERE note ILIKE '%toll plaza%'", Cancellation));

        await WorkOutAsync(factory, 2028);

        renamed.ShouldBeGreaterThan(0);
        IHtmlDocument page = await PageAsync(client, $"{Thinking}&all=true");
        page.QuerySelectorAll("[data-testid='mnl-story-panel-row'] h3").Select(title => title.TextContent.Trim()).ShouldContain($"You keep paying {Name}");
        page.QuerySelectorAll("#insights-stories b, #insights-stories script").ShouldBeEmpty();
    }

    [Test]
    public async Task WhatTheModelNoticedIsMarkedAndCanBePutAway()
    {
        StoryModel model = new();
        model.Notices = asked => $$"""
            { "stories": [
                { "facts": ["{{asked.KeyOf("Groceries")}}", "{{asked.KeyOf("income is below plan")}}"], {{StoryModel.Text("These things meet here")[1..]}},
                { "facts": ["{{asked.KeyOf("Groceries")}}"], {{StoryModel.Text("One thing on its own")[1..]}}
            ] }
            """;
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        await WorkOutAsync(factory, 2028);

        Story noticed = (await ResultAsync(factory, 2028)).Stories.Where(story => story.IsNoticed).ShouldHaveSingleItem();
        IHtmlDocument page = await PageAsync(client, Watching);
        TitleOf(page).ShouldBe("These things meet here");
        page.ByTestId("mnl-story-panel-label").TextContent.ShouldBe("Menlo noticed");
        page.FindByTestId("mnl-story-panel-effect").ShouldBeNull();

        await client.HtmxAsync(HttpMethod.Post, "/insights/2028/put-away?tab=watching", new Dictionary<string, string> { ["key"] = noticed.Key });
        (await PageAsync(client, Watching)).FindByTestId("mnl-story-panel-open").ShouldBeNull();

        // The same facts notice the same, without asking, and it stays away
        await WorkOutAsync(factory, 2028);
        model.Noticing.Count.ShouldBe(1);
        (await PageAsync(client, Watching)).FindByTestId("mnl-story-panel-open").ShouldBeNull();
    }

    [Test]
    public async Task OnlyTheCurrentYearIsLookedAtForSomethingNew()
    {
        StoryModel model = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), model);

        await WorkOutAsync(factory, 2027);

        model.Stories.ShouldNotBeEmpty();
        model.Noticing.ShouldBeEmpty();
    }

    private PostgresTestWebApplicationFactory Factory(string copy, StoryModel model, string? isOn = "true", TimeProvider? clock = null)
    {
        Dictionary<string, string?> settings = [];
        if (isOn is not null)
        {
            settings["Menlo:Insights:Stories"] = isOn;
        }

        return insights.CreateFactoryOn(
            copy,
            clock: clock,
            configuration: settings,
            configureServices: services => services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(model))));
    }

    private static async Task WorkOutAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();
        runs.StartOrJoin(year);
        await runs.WhenIdleAsync().WaitAsync(Cancellation);
    }

    private static async Task NightAsync(PostgresTestWebApplicationFactory factory, DateOnly night)
    {
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();
        await runs.StartNightAsync(night, Cancellation);
        await runs.WhenIdleAsync().WaitAsync(Cancellation);
    }

    private static async Task<IHtmlDocument> PageAsync(HttpClient client, string url) => await (await client.GetAsync(url, Cancellation)).DocumentAsync();

    private static string TitleOf(IHtmlDocument page) => page.QuerySelector("[data-testid='mnl-story-panel-open'] h3")!.TextContent.Trim();

    private static async Task<YearResult> ResultAsync(PostgresTestWebApplicationFactory factory, int year) =>
        (await WithAsync<KeptInsights, IReadOnlyDictionary<int, YearInsights>>(factory, kept => kept.AllAsync(Cancellation)))[year].Result.ShouldNotBeNull();

    private static Task<List<InsightsRun>> RunsAsync(PostgresTestWebApplicationFactory factory) =>
        WithAsync<IInsightsContext, List<InsightsRun>>(factory, context => context.InsightsRuns.AsNoTracking().OrderBy(run => run.Night).ToListAsync(Cancellation));

    private static async Task<TResult> WithAsync<TService, TResult>(PostgresTestWebApplicationFactory factory, Func<TService, Task<TResult>> act)
        where TService : notnull
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }
}
