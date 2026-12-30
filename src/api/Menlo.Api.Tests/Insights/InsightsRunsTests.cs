using Menlo.Api.Budget;
using Menlo.Api.Insights;
using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Common;
using Menlo.Application.Insights;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Menlo.Lib.Insights.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Menlo.Api.Tests.Insights;

/// <summary>
/// The nights of Insights and what they keep, on copies of the made-up household in October 2028. It has covered months
/// from 2024 on.
/// </summary>
[ClassDataSource<InsightsFixture>(Shared = SharedType.PerTestSession)]
public sealed class InsightsRunsTests(InsightsFixture insights) : TestFixture
{
    private static readonly DateOnly Tonight = new(2028, 10, 11);

    // 23:30 in South Africa, two and a half hours before the agent's run
    private static readonly DateTimeOffset Evening = new(2028, 10, 10, 21, 30, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ANightWorksOutEveryYearWithTheCurrentOneFirstAndTheNextOnlyWhatChanged()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());

        await NightAsync(factory, Tonight);
        await NightAsync(factory, Tonight.AddDays(1));

        await PayMoreAsync(factory, 2028);
        await NightAsync(factory, Tonight.AddDays(2));

        // The years after it are compared with it
        await PayMoreAsync(factory, 2026);
        await NightAsync(factory, Tonight.AddDays(3));

        List<InsightsRun> runs = await RunsAsync(factory);
        runs.Select(run => run.Outcome).ShouldAllBe(outcome => outcome == InsightsRunOutcome.Completed);
        runs.Select(run => run.Night).ShouldBe([Tonight, Tonight.AddDays(1), Tonight.AddDays(2), Tonight.AddDays(3)]);
        runs.Select(run => string.Join(' ', run.Years)).ShouldBe(["2028 2027 2026 2025 2024", "", "2028", "2028 2027 2026"]);
    }

    [Test]
    public async Task WhatIsKeptIsWhatTheRulesFind()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(await insights.CopyAsync());

        await NightAsync(factory, Tonight);

        HouseholdHistory history = await WithAsync<HouseholdHistoryQuery, HouseholdHistory>(factory, query => query.ReadAsync(Cancellation));
        foreach (HistoryYear year in history.CoveredYears)
        {
            Inflation? inflation = await WithAsync<IInflationRates, Inflation?>(factory, rates => rates.OnAsync(history.LastCoveredDay(year.Year), Cancellation));
            YearResult kept = (await KeptAsync(factory))[year.Year].Result.ShouldNotBeNull();

            kept.Stories.Select(story => (story.Key, story.Tab, story.Effect, story.Text.Title, story.Text.Sentence))
                .ShouldBe(InsightFinder.Find(history, inflation, year.Year).Select(story => (story.Key, story.Tab, story.Effect, story.Text.Title, story.Text.Sentence)));
            kept.Verdict.Difference.ShouldBe(YearVerdict.Of(history, year).Difference);
            kept.Inflation.ShouldBe(inflation);
        }
    }

    [Test]
    public async Task HowOftenItRunsIsReadFromTheSavedRunsSoARestartChangesNothing()
    {
        string copy = await insights.CopyAsync();
        foreach (int days in new[] { 0, 6, 7 })
        {
            await using PostgresTestWebApplicationFactory restarted = Factory(copy, configuration: new() { ["Menlo:Insights:EveryDays"] = "7" });
            await NightAsync(restarted, Tonight.AddDays(days));

            // What a member asks for in between is for one year, so it doesn't hold off the others
            restarted.Services.GetRequiredService<InsightsRuns>().StartOrJoin(2028);
            await restarted.Services.GetRequiredService<InsightsRuns>().WhenIdleAsync();
        }

        await using PostgresTestWebApplicationFactory factory = insights.CreateFactoryOn(copy);
        (await RunsAsync(factory)).Select(run => run.Night).OfType<DateOnly>().Order().ShouldBe([Tonight, Tonight.AddDays(7)]);
    }

    [Test]
    public async Task ARunThatFailsKeepsTheYearsItDidAndTheLastResultOfTheOthersAndTheNextNightTriesAgain()
    {
        ScriptedInflation inflation = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), inflation, configuration: new() { ["Menlo:Insights:EveryDays"] = "7" });
        await NightAsync(factory, Tonight);
        IReadOnlyDictionary<int, YearInsights> before = await KeptAsync(factory);

        inflation.Answer = (year, _) => year == 2026
            ? throw new InvalidOperationException("It broke.")
            : Task.FromResult<Inflation?>(new Inflation(9m, new DateOnly(year, 1, 1)));
        await NightAsync(factory, Tonight.AddDays(7));

        InsightsRun failed = (await RunsAsync(factory))[^1];
        failed.Outcome.ShouldBe(InsightsRunOutcome.Failed);
        failed.Years.ShouldBe([2028, 2027]);
        IReadOnlyDictionary<int, YearInsights> after = await KeptAsync(factory);
        after[2028].Result!.Inflation!.Percent.ShouldBe(9m);
        after[2026].Fingerprint.ShouldBe(before[2026].Fingerprint);
        after[2026].Result!.Inflation!.Percent.ShouldBe(4.5m);

        inflation.Answer = (year, _) => Task.FromResult<Inflation?>(new Inflation(9m, new DateOnly(year, 1, 1)));
        await NightAsync(factory, Tonight.AddDays(8));
        (await RunsAsync(factory))[^1].Years.ShouldBe([2026, 2025, 2024]);
    }

    [Test]
    public async Task ARunThatTakesTooLongIsStoppedAndKeepsTheYearsItDid()
    {
        FakeTimeProvider clock = new(Evening);
        ScriptedInflation inflation = new();
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        inflation.Answer = async (year, stopped) =>
        {
            if (year == 2027)
            {
                waiting.SetResult();
                await Task.Delay(Timeout.Infinite, stopped);
            }

            return null;
        };
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), inflation, clock);
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();
        await runs.StartNightAsync(Tonight, Cancellation);
        await waiting.Task.WaitAsync(Cancellation);

        clock.Advance(TimeSpan.FromHours(2) - TimeSpan.FromSeconds(1));
        runs.IsGoing.ShouldBeTrue();
        clock.Advance(TimeSpan.FromSeconds(1));
        await runs.WhenIdleAsync().WaitAsync(Cancellation);

        runs.IsGoing.ShouldBeFalse();
        InsightsRun stopped = (await RunsAsync(factory)).First(run => run.Night == Tonight);
        stopped.Outcome.ShouldBe(InsightsRunOutcome.TimedOut);
        stopped.Years.ShouldBe([2028]);
        (stopped.EndedAt - stopped.StartedAt).ShouldBe(TimeSpan.FromHours(2));
        (await KeptAsync(factory)).Keys.ShouldBe([2028]);
    }

    [Test]
    [Arguments(AgentEnd.Completes)]
    [Arguments(AgentEnd.Fails)]
    [Arguments(AgentEnd.TimesOut)]
    public async Task ItStartsWhenTheAgentsRunHasEndedHoweverItEndedAndNeverBefore(AgentEnd end)
    {
        FakeTimeProvider clock = new(Evening);
        GatedAgent agent = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), clock: clock, agent: agent);
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();

        await StepUntilAsync(clock, () => agent.Started.Task.IsCompleted);
        await Task.Delay(300, Cancellation);
        runs.IsGoing.ShouldBeFalse();
        (await RunsAsync(factory)).ShouldBeEmpty();
        (await KeptAsync(factory)).ShouldBeEmpty();

        switch (end)
        {
            case AgentEnd.Completes:
                agent.Gate.SetResult(new AgentRunSummary(0, 0));
                break;
            case AgentEnd.Fails:
                agent.Gate.SetException(new InvalidOperationException("The agent broke."));
                break;
            default:
                clock.Advance(TimeSpan.FromMinutes(30));
                break;
        }

        InsightsRun run = await FirstRunAsync(factory);
        run.Night.ShouldBe(Tonight);
        run.Outcome.ShouldBe(InsightsRunOutcome.Completed);
        run.Years.Count.ShouldBe(5);
        AgentRunDto agents = factory.Services.GetRequiredService<BudgetAgent>().LastRun(2028).ShouldNotBeNull();
        run.StartedAt.ShouldBeGreaterThanOrEqualTo(agents.FinishedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task WithNoBudgetForTheAgentItStartsAtOnce()
    {
        // In 2030 the household has no budget of the year
        FakeTimeProvider clock = new(new DateTimeOffset(2030, 1, 10, 21, 30, 0, TimeSpan.Zero));
        GatedAgent agent = new();
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), clock: clock, agent: agent);
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();

        await StepUntilAsync(clock, () => runs.IsGoing || !runs.WhenIdleAsync().Equals(Task.CompletedTask));

        (await FirstRunAsync(factory)).Years.ShouldBe([2028, 2027, 2026, 2025, 2024]);
        agent.Started.Task.IsCompleted.ShouldBeFalse();
    }

    [Test]
    public async Task WhileItIsOffNothingRunsAtNightAndTheAgentStillDoes()
    {
        FakeTimeProvider clock = new(Evening);
        GatedAgent agent = new();
        agent.Gate.SetResult(new AgentRunSummary(0, 0));
        await using PostgresTestWebApplicationFactory factory = Factory(
            await insights.CopyAsync(), clock: clock, agent: agent, configuration: new() { ["Menlo:Insights:Enabled"] = "false" });
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();

        await StepUntilAsync(clock, () => agent.Started.Task.IsCompleted);
        await Task.Delay(300, Cancellation);

        agent.Started.Task.IsCompleted.ShouldBeTrue();
        (await RunsAsync(factory)).ShouldBeEmpty();

        runs.StartOrJoin(2027);
        await runs.WhenIdleAsync();
        (await RunsAsync(factory)).ShouldHaveSingleItem().Years.ShouldBe([2027]);
    }

    [Test]
    public async Task ANightWaitsForARunThatAMemberAskedFor()
    {
        ScriptedInflation inflation = new();
        TaskCompletionSource<Inflation?> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        inflation.Answer = (_, _) => gate.Task;
        await using PostgresTestWebApplicationFactory factory = Factory(await insights.CopyAsync(), inflation);
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();

        runs.StartOrJoin(2027);
        runs.StartOrJoin(2027);
        Task night = runs.StartNightAsync(Tonight, Cancellation);
        gate.SetResult(null);
        await night;
        await runs.WhenIdleAsync();

        List<InsightsRun> ended = await RunsAsync(factory);
        ended.Count.ShouldBe(2);
        ended.Single(run => run.Night is null).Years.ShouldBe([2027]);
        ended.Single(run => run.Night == Tonight).Years.ShouldBe([2028, 2026, 2025, 2024]);
    }

    [Test]
    [Arguments("EveryDays", "0")]
    [Arguments("EveryDays", "often")]
    [Arguments("RunTimeout", "00:00:00")]
    [Arguments("Enabled", "maybe")]
    public async Task AWrongSettingStopsTheAppAtTheStart(string setting, string value)
    {
        await using TestWebApplicationFactory factory = new()
        {
            ConfigurationOverrides = new Dictionary<string, string?> { [$"Menlo:Insights:{setting}"] = value }
        };

        Exception exception = Should.Throw<Exception>(() => factory.CreateClient());

        exception.ToString().ShouldContain($"Menlo:Insights:{setting}");
    }

    public enum AgentEnd
    {
        Completes,
        Fails,
        TimesOut
    }

    private PostgresTestWebApplicationFactory Factory(
        string copy,
        ScriptedInflation? inflation = null,
        TimeProvider? clock = null,
        GatedAgent? agent = null,
        Dictionary<string, string?>? configuration = null) =>
        insights.CreateFactoryOn(
            copy,
            clock: clock,
            configuration: configuration,
            configureServices: services =>
            {
                if (inflation is not null)
                {
                    services.Replace(ServiceDescriptor.Singleton<IInflationRates>(inflation));
                }

                services.Replace(ServiceDescriptor.Singleton<IAgentRunner>(agent ?? new GatedAgent()));
            });

    private static async Task NightAsync(PostgresTestWebApplicationFactory factory, DateOnly night)
    {
        InsightsRuns runs = factory.Services.GetRequiredService<InsightsRuns>();
        await runs.StartNightAsync(night, Cancellation);
        await runs.WhenIdleAsync();
    }

    // Moves the largest payment of March up, on a line, so that the year's figures change
    private static Task PayMoreAsync(PostgresTestWebApplicationFactory factory, int year) =>
        WithAsync<MenloDbContext, int>(factory, context => context.Database.ExecuteSqlAsync(
            $"""
            UPDATE budget.payment_splits SET amount = amount + 1000 WHERE id = (
                SELECT split.id FROM budget.payment_splits split JOIN budget.payments payment ON payment.id = split.payment_id
                WHERE date_part('year', payment.date) = {year} AND date_part('month', payment.date) = 3 AND split.line_id IS NOT NULL
                ORDER BY split.amount DESC, split.id LIMIT 1)
            """,
            Cancellation));

    private static async Task<InsightsRun> FirstRunAsync(PostgresTestWebApplicationFactory factory)
    {
        while (true)
        {
            if (await RunsAsync(factory) is [var run, ..])
            {
                return run;
            }

            await Task.Delay(50, Cancellation);
        }
    }

    private static async Task StepUntilAsync(FakeTimeProvider clock, Func<bool> done)
    {
        for (int step = 0; step < 12 && !done(); step++)
        {
            await Task.Delay(50, Cancellation);
            clock.Advance(TimeSpan.FromMinutes(15));
            await Task.Delay(50, Cancellation);
        }

        await Task.Delay(100, Cancellation);
    }

    private static Task<List<InsightsRun>> RunsAsync(PostgresTestWebApplicationFactory factory) =>
        WithAsync<IInsightsContext, List<InsightsRun>>(factory, async context =>
            [.. (await context.InsightsRuns.AsNoTracking().ToListAsync(Cancellation)).OrderBy(run => run.Night).ThenBy(run => run.StartedAt)]);

    private static Task<IReadOnlyDictionary<int, YearInsights>> KeptAsync(PostgresTestWebApplicationFactory factory) =>
        WithAsync<KeptInsights, IReadOnlyDictionary<int, YearInsights>>(factory, kept => kept.AllAsync(Cancellation));

    private static async Task<TResult> WithAsync<TService, TResult>(PostgresTestWebApplicationFactory factory, Func<TService, Task<TResult>> act)
        where TService : notnull
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        return await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private sealed class GatedAgent : IAgentRunner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<AgentRunSummary> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<AgentRunSummary> RunAsync(int year, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            return Gate.Task.WaitAsync(cancellationToken);
        }
    }
}
