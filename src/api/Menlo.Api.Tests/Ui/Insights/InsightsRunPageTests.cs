using AngleSharp.Html.Dom;
using Menlo.Api.Insights;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Ui.Insights;
using Menlo.Application.Common;
using Menlo.Application.Insights;
using Menlo.Lib.Insights;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;

namespace Menlo.Api.Tests.Ui.Insights;

/// <summary>
/// "Work it out again" and when a year was worked out, on copies of the made-up household on 10 October 2028.
/// </summary>
[ClassDataSource<InsightsFixture>(Shared = SharedType.PerTestSession)]
public sealed class InsightsRunPageTests(InsightsFixture insights) : TestFixture
{
    private const string Latest = "/insights/runs/latest?year=2028";

    private static readonly DateTimeOffset Noon = new(2028, 10, 10, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [Arguments("2028-10-10T00:14:00Z", false, "Worked out today at 02:14")]
    [Arguments("2028-10-09T21:59:00Z", false, "Worked out on 9 October")]
    [Arguments("2028-10-03T00:14:00Z", true, "Worked out on 3 October. The last try didn't finish.")]
    [Arguments("2027-12-31T21:14:00Z", false, "Worked out on 31 December 2027")]
    [Arguments(null, true, "The last try didn't finish.")]
    [Arguments(null, false, null)]
    public void ItSaysWhenTheYearWasWorkedOut(string? at, bool failed, string? text) =>
        InsightsRunModel.Of(2028, false, new KeptState(at is null ? null : DateTimeOffset.Parse(at), failed), Noon).Text.ShouldBe(text);

    [Test]
    public async Task TwoClicksGiveOneRunAndThePageSaysSoUntilItIsDone()
    {
        ScriptedInflation inflation = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), inflation);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        IHtmlDocument first = await PageAsync(client, "/insights?year=2028");
        first.FindByTestId("insights-run-text").ShouldBeNull();
        first.ByTestId("insights-run-start").Closest("form")!.GetAttribute("hx-post").ShouldBe("/insights/2028/runs");

        TaskCompletionSource<Inflation?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        inflation.Answer = (_, _) => gate.Task;
        IHtmlDocument started = await (await StartAsync(client, 2028)).DocumentAsync();
        IHtmlDocument again = await (await StartAsync(client, 2028)).DocumentAsync();

        foreach (IHtmlDocument region in new[] { started, again })
        {
            region.ByTestId("insights-run-text").TextContent.ShouldBe("Working it out…");
            region.ByTestId("insights-run-start").GetAttribute("aria-disabled").ShouldBe("true");
            region.ByTestId("insights-run-start").GetAttribute("type").ShouldBe("button");
            region.ByTestId("insights-run").GetAttribute("hx-get").ShouldBe(Latest);
            region.ByTestId("insights-run").GetAttribute("hx-trigger").ShouldBe("every 5s");
        }

        (await client.HtmxAsync(HttpMethod.Get, Latest)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        gate.SetResult(null);
        await factory.Services.GetRequiredService<InsightsRuns>().WhenIdleAsync();
        HttpResponseMessage done = await client.HtmxAsync(HttpMethod.Get, Latest);

        done.Triggers().ShouldContain("insights-worked-out");
        IHtmlDocument ended = await done.DocumentAsync();
        ended.ByTestId("insights-run-text").TextContent.ShouldBe("Worked out today at 12:00");
        ended.ByTestId("insights-run").HasAttribute("hx-trigger").ShouldBeFalse();
        ended.ByTestId("insights-run-start").HasAttribute("aria-disabled").ShouldBeFalse();
        (await WithAsync<IInsightsContext, int>(factory, context => context.InsightsRuns.CountAsync(Cancellation))).ShouldBe(1);
    }

    [Test]
    public async Task ThePageShowsWhatWasKeptUntilItIsWorkedOutAgain()
    {
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await WorkOutAsync(factory, client, 2028);
        await WithAsync<MenloDbContext, int>(factory, context => context.Database.ExecuteSqlAsync(
            $"UPDATE budget.lines SET name = 'Schooling' WHERE name = 'School fees'", Cancellation));
        const string Story = "/insights?year=2028&tab=thinking&item=3";

        IHtmlDocument kept = await PageAsync(client, Story);
        TitleOf(kept).ShouldBe("School fees went up and stayed up");
        (await PageAsync(client, kept.ByTestId("mnl-story-panel-more").GetAttribute("href")!)).ByTestId("line-figures-title").TextContent.Trim().ShouldBe("Schooling");

        await WorkOutAsync(factory, client, 2028);
        TitleOf(await PageAsync(client, Story)).ShouldBe("Schooling went up and stayed up");
    }

    [Test]
    public async Task AResultThatCanNotBeReadCountsAsNoneAndIsWorkedOutAtNight()
    {
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();
        await runs.StartNightAsync(new DateOnly(2028, 10, 10), Cancellation);
        await runs.WhenIdleAsync();
        await WithAsync<MenloDbContext, int>(factory, context => context.Database.ExecuteSqlAsync(
            $"UPDATE insights.years SET result = {"""{"older": true}"""}::jsonb WHERE year IN (2027, 2028)", Cancellation));

        TitleOf(await PageAsync(client, "/insights")).ShouldBe("Groceries rose faster than inflation");

        await runs.StartNightAsync(new DateOnly(2028, 10, 11), Cancellation);
        await runs.WhenIdleAsync();
        (await WithAsync<KeptInsights, bool>(factory, async kept => (await kept.AllAsync(Cancellation)).Values.All(year => year.Result is not null))).ShouldBeTrue();
    }

    [Test]
    public async Task ARunThatFailedLeavesTheLastResultAndThePageSaysSo()
    {
        ScriptedInflation inflation = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), inflation);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await WorkOutAsync(factory, client, 2028);

        inflation.Answer = (_, _) => throw new InvalidOperationException("It broke.");
        await WorkOutAsync(factory, client, 2028);

        IHtmlDocument page = await PageAsync(client, "/insights?year=2028");
        page.ByTestId("insights-run-text").TextContent.ShouldBe("Worked out today at 12:00. The last try didn't finish.");
        TitleOf(page).ShouldBe("Groceries rose faster than inflation");
    }

    [Test]
    public async Task WithoutHtmxItGoesBackToTheYear()
    {
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync());
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }, Cancellation);

        HttpResponseMessage response = await client.PostAsync("/insights/2027/runs", null, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().ToString().ShouldBe("/insights?year=2027");
        await factory.Services.GetRequiredService<InsightsRuns>().WhenIdleAsync();
    }

    [Test]
    public async Task AReaderMayWorkItOutAndSomeoneWithoutABudgetRoleMayNot()
    {
        await using PostgresTestWebApplicationFactory other = insights.CreateFactory(role: "Menlo.Other");
        using HttpClient client = await other.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        (await StartAsync(client, 2028)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await client.HtmxAsync(HttpMethod.Get, Latest)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        await using PostgresTestWebApplicationFactory reader = insights.CreateFactory(role: "Menlo.Reader");
        (await PageAsync(reader.CreateClient(), "/insights")).FindByTestId("insights-run-start").ShouldNotBeNull();
    }

    private PostgresTestWebApplicationFactory Factory(string copy, ScriptedInflation? inflation = null) => insights.CreateFactoryOn(
        copy,
        configureServices: services => services.Replace(ServiceDescriptor.Singleton<IInflationRates>(inflation ?? new ScriptedInflation())));

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, int year) => client.HtmxAsync(HttpMethod.Post, $"/insights/{year}/runs");

    private static async Task WorkOutAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await StartAsync(client, year)).EnsureSuccessStatusCode();
        await factory.Services.GetRequiredService<InsightsRuns>().WhenIdleAsync();
    }

    private static async Task<IHtmlDocument> PageAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    private static async Task<TResult> WithAsync<TService, TResult>(PostgresTestWebApplicationFactory factory, Func<TService, Task<TResult>> act)
        where TService : notnull
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static string TitleOf(IHtmlDocument page) => page.QuerySelector("[data-testid='mnl-story-panel-open'] h3")!.TextContent;
}
