using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The agent's runs against a real PostgreSQL database: "Check now", joining a run that is going, the timeout, the
/// status, and the nightly worker with a fake clock.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetAgentEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task CheckNowStartsARunThatWritesTheSuggestionsAndTheStatusCountsThem()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), services => ModelIs(services, available: true));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        HttpResponseMessage started = await client.PostAsync($"/api/budgets/{year}/agent/runs", null, Cancellation);
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);
        AgentStatusDto status = (await client.GetFromJsonAsync<AgentStatusDto>($"/api/budgets/{year}/agent/status", Json, Cancellation)).ShouldNotBeNull();

        started.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        status.ShouldSatisfyAllConditions(
            s => s.Running.ShouldBeFalse(),
            s => s.ModelAvailable.ShouldBeTrue(),
            s => s.OpenSuggestions.ShouldBe(1),
            s => s.LastRun!.Outcome.ShouldBe(AgentRunOutcome.Completed),
            s => s.LastRun!.Created.ShouldBe(1),
            s => s.LastRun!.Replaced.ShouldBe(0),
            s => s.LastRun!.FinishedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task TheStatusSaysWhenTheModelIsDownAndStillWorks()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), services => ModelIs(services, available: false));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        AgentStatusDto status = (await client.GetFromJsonAsync<AgentStatusDto>($"/api/budgets/{year}/agent/status", Json, Cancellation)).ShouldNotBeNull();

        status.ShouldSatisfyAllConditions(
            s => s.ModelAvailable.ShouldBeFalse(),
            s => s.Running.ShouldBeFalse(),
            s => s.LastRun.ShouldBeNull(),
            s => s.OpenSuggestions.ShouldBe(0));
    }

    [Test]
    public async Task CheckNowDuringARunJoinsItInsteadOfStartingASecond()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        ScriptedRunner runner = new() { Gate = new TaskCompletionSource<AgentRunSummary>() };
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), services => Use(services, runner));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        AgentRunDto first = await StartAsync(client, year);
        AgentRunDto second = await StartAsync(client, year);
        AgentStatusDto running = (await client.GetFromJsonAsync<AgentStatusDto>($"/api/budgets/{year}/agent/status", Json, Cancellation)).ShouldNotBeNull();
        runner.Gate.SetResult(new AgentRunSummary(2, 1));
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);
        AgentStatusDto done = (await client.GetFromJsonAsync<AgentStatusDto>($"/api/budgets/{year}/agent/status", Json, Cancellation)).ShouldNotBeNull();

        runner.Calls.ShouldBe(1);
        second.StartedAt.ShouldBe(first.StartedAt);
        running.Running.ShouldBeTrue();
        done.ShouldSatisfyAllConditions(
            s => s.Running.ShouldBeFalse(),
            s => s.LastRun!.Created.ShouldBe(2),
            s => s.LastRun!.Replaced.ShouldBe(1));
    }

    [Test]
    public async Task ARunThatTakesTooLongIsStoppedAndTheNextCheckNowStartsAFreshOne()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        FakeTimeProvider clock = new(new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        ScriptedRunner runner = new() { Gate = new TaskCompletionSource<AgentRunSummary>() };
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            configureServices: services =>
            {
                Use(services, runner);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        BudgetAgent agent = may.Services.GetRequiredService<BudgetAgent>();

        await StartAsync(client, year);

        // The run starts on another thread: the timeout can only fire once it is going, so wait for the runner
        await WaitUntilAsync(() => runner.Calls == 1);
        clock.Advance(TimeSpan.FromMinutes(10));
        await agent.WhenIdleAsync(year);
        AgentRunDto? stopped = agent.LastRun(year);
        await StartAsync(client, year);
        await WaitUntilAsync(() => runner.Calls == 2);

        stopped!.Outcome.ShouldBe(AgentRunOutcome.TimedOut);
        runner.Calls.ShouldBe(2);
        agent.LastRun(year)!.Outcome.ShouldBe(AgentRunOutcome.Running);
    }

    [Test]
    public async Task ARunAsksTheModelForTheAnalysisOnceAfterTheFollowSuggestions()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        EmptyAnalysisChat chat = new();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero),
            services =>
            {
                ModelIs(services, available: true);
                UseChat(services, chat);
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        await StartAsync(client, year);
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);

        AgentRunDto run = may.Services.GetRequiredService<BudgetAgent>().LastRun(year).ShouldNotBeNull();
        run.Outcome.ShouldBe(AgentRunOutcome.Completed);
        run.Created.ShouldBe(1);
        chat.Calls.ShouldBe(1);
    }

    [Test]
    public async Task AFailedAnalysisLeavesTheFollowSuggestionsAndTheRunCompleted()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        EmptyAnalysisChat chat = new(fails: true);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero),
            services =>
            {
                ModelIs(services, available: true);
                UseChat(services, chat);
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        await StartAsync(client, year);
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);

        AgentRunDto run = may.Services.GetRequiredService<BudgetAgent>().LastRun(year).ShouldNotBeNull();
        run.Outcome.ShouldBe(AgentRunOutcome.Completed);
        run.Created.ShouldBe(1);
        chat.Calls.ShouldBe(1);
    }

    [Test]
    public async Task WithTheModelDownARunMakesTheFollowSuggestionsAndDoesNotAskTheModel()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        EmptyAnalysisChat chat = new();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero),
            services =>
            {
                ModelIs(services, available: false);
                UseChat(services, chat);
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        await StartAsync(client, year);
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);

        AgentRunDto run = may.Services.GetRequiredService<BudgetAgent>().LastRun(year).ShouldNotBeNull();
        run.Outcome.ShouldBe(AgentRunOutcome.Completed);
        run.Created.ShouldBe(1);
        chat.Calls.ShouldBe(0);
    }

    [Test]
    public async Task ARunThatFailsIsRecordedAsFailed()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        ScriptedRunner runner = new() { Fails = true };
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), services => Use(services, runner));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        await StartAsync(client, year);
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);

        may.Services.GetRequiredService<BudgetAgent>().LastRun(year)!.Outcome.ShouldBe(AgentRunOutcome.Failed);
    }

    [Test]
    public async Task AYearWithNoBudgetHasNothingToRunOrReport()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage run = await client.PostAsync($"/api/budgets/{year}/agent/runs", null, Cancellation);
        HttpResponseMessage status = await client.GetAsync($"/api/budgets/{year}/agent/status", Cancellation);

        run.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        status.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheEndpointsAnswer404WhileTheBudgetIsOff()
    {
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage run = await client.PostAsync("/api/budgets/2026/agent/runs", null, Cancellation);
        HttpResponseMessage status = await client.GetAsync("/api/budgets/2026/agent/status", Cancellation);

        run.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        status.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheNightlyWorkerRunsTheCurrentYearAtTheSetLocalTime()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        FakeTimeProvider clock = new(new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        ScriptedRunner runner = new();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            configureServices: services =>
            {
                Use(services, runner);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        _ = may.Services;

        // 12:00 local; the run is due at 02:00 local, which is 00:00 UTC, so it must not run before then
        await StepUntilAsync(clock, TimeSpan.FromHours(13), () => runner.Calls > 0);
        runner.Calls.ShouldBe(0);
        await StepUntilAsync(clock, TimeSpan.FromHours(2), () => runner.Calls > 0);

        runner.Calls.ShouldBe(1);
        runner.Years.ShouldBe([year]);
    }

    [Test]
    public async Task TheNightlyWorkerDoesNotMakeUpForANightItWokeTooLateFor()
    {
        int year = TestYears.Next();
        await SetUpAsync(year);
        FakeTimeProvider clock = new(new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        ScriptedRunner runner = new();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            configureServices: services =>
            {
                Use(services, runner);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        _ = may.Services;
        await Task.Delay(500, Cancellation);

        // The machine sleeps through the whole night and wakes at 05:00 local, hours after the 02:00 run was due
        clock.Advance(TimeSpan.FromHours(19));
        await Task.Delay(500, Cancellation);

        runner.Calls.ShouldBe(0);
    }

    private static async Task WaitUntilAsync(Func<bool> done)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!done())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private static async Task StepUntilAsync(FakeTimeProvider clock, TimeSpan total, Func<bool> done)
    {
        TimeSpan step = TimeSpan.FromMinutes(30);
        for (TimeSpan spent = TimeSpan.Zero; spent < total && !done(); spent += step)
        {
            await Task.Delay(25, Cancellation);
            clock.Advance(step);
        }

        await Task.Delay(100, Cancellation);
    }

    private static async Task<AgentRunDto> StartAsync(HttpClient client, int year)
    {
        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/agent/runs", null, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        return (await response.Content.ReadFromJsonAsync<AgentRunDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static void Use(IServiceCollection services, ScriptedRunner runner)
    {
        services.RemoveAll<IAgentRunner>();
        services.AddSingleton<IAgentRunner>(runner);
        ModelIs(services, available: true);
    }

    private static void ModelIs(IServiceCollection services, bool available)
    {
        services.RemoveAll<IModelProbe>();
        services.AddSingleton<IModelProbe>(new ScriptedModelProbe(available));
        UseChat(services, new EmptyAnalysisChat());
    }

    private static void UseChat(IServiceCollection services, IChatClient chat)
    {
        services.RemoveAll<IChatClient>();
        services.AddSingleton(chat);
    }

    // Answers every call with an analysis that finds nothing, and counts them
    private sealed class EmptyAnalysisChat(bool fails = false) : IChatClient
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);

            return fails
                ? throw new HttpRequestException("refused")
                : Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"negativeNets":[],"causes":[],"roomToCut":[]}""")));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class ScriptedModelProbe(bool available) : IModelProbe
    {
        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(available);
    }

    private sealed class ScriptedRunner : IAgentRunner
    {
        private int _calls;
        private readonly List<int> _years = [];

        public TaskCompletionSource<AgentRunSummary>? Gate { get; init; }

        public bool Fails { get; init; }

        public int Calls => Volatile.Read(ref _calls);

        public IReadOnlyList<int> Years
        {
            get
            {
                lock (_years)
                {
                    return [.. _years];
                }
            }
        }

        public async Task<AgentRunSummary> RunAsync(int year, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            lock (_years)
            {
                _years.Add(year);
            }

            if (Fails)
            {
                throw new InvalidOperationException("The run broke.");
            }

            return Gate is null ? new AgentRunSummary(0, 0) : await Gate.Task.WaitAsync(cancellationToken);
        }
    }

    // A Food line planning R2 500 a month from January, set up in January so the plan can be committed from month 1
    private async Task<(LineDto Line, User Member)> SetUpAsync(int year)
    {
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await UserApiTestData.ProvisionUserAsync(
            january.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Follow Member");
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                home.Id,
                "Food",
                LineDirection.Expense,
                LineType.Variable,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        LineDto line = (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(1, [new LineAmountDto(line.Id, 2500m)]),
            Cancellation)).EnsureSuccessStatusCode();

        return (line, member);
    }

    private static Task PayAsync(
        PostgresTestWebApplicationFactory factory, int year, Guid lineId, User member, params object[] monthsAndAmounts) =>
        PayAsync(factory, year, lineId, member, PaymentKind.ExpensePayment, monthsAndAmounts);

    private static async Task PayAsync(
        PostgresTestWebApplicationFactory factory, int year, Guid lineId, User member, PaymentKind kind, params object[] monthsAndAmounts)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        for (int i = 0; i < monthsAndAmounts.Length; i += 2)
        {
            Money amount = Money.Create((decimal)monthsAndAmounts[i + 1], "ZAR").Value;
            context.Payments.Add(Payment.Record(budget, new NewPayment(
                kind,
                new DateOnly(year, (int)monthsAndAmounts[i], 14),
                amount,
                member.Id,
                null,
                [new NewPaymentSplit(new LineId(lineId), null, amount)])).Value);
        }

        await context.SaveChangesAsync(Cancellation);
    }
}
