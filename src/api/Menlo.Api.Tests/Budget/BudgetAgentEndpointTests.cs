using CSharpFunctionalExtensions;
using Menlo.AI.Interfaces;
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
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using System.Net;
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

    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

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
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year).WaitAsync(WaitLimit, Cancellation);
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
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year).WaitAsync(WaitLimit, Cancellation);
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
        await runner.WaitForCallsAsync(1);
        clock.Advance(TimeSpan.FromMinutes(30));
        await agent.WhenIdleAsync(year).WaitAsync(WaitLimit, Cancellation);
        AgentRunDto? stopped = agent.LastRun(year);
        await StartAsync(client, year);
        await runner.WaitForCallsAsync(2);

        stopped!.Outcome.ShouldBe(AgentRunOutcome.TimedOut);
        runner.Calls.ShouldBe(2);
        agent.LastRun(year)!.Outcome.ShouldBe(AgentRunOutcome.Running);
    }

    [Test]
    public async Task ARunHasTheAnalysisAgentReadTheBudgetAfterTheFollowSuggestions()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        AnalysisChat chat = new();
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
        chat.Calls.ShouldBe(6);
    }

    [Test]
    public async Task AFailedAnalysisLeavesTheFollowSuggestionsAndTheRunCompleted()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        AnalysisChat chat = new(fails: true);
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
    public async Task ARunPublishesTheCheckedCandidatesAsSuggestionsReplacesThemWhenTheFiguresMoveAndRemembersDismisses()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        AnalysisChat chat = new(propose: calls => calls == 1
            ? new FunctionCallContent("2", "follow_line", new Dictionary<string, object?>
            {
                ["line"] = "L1",
                ["fromMonth"] = 6,
                ["reason"] = "Food is paid at about R3 200."
            })
            : null);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero),
            services =>
            {
                ModelIs(services, available: true);
                UseChat(services, chat);
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        BudgetAgent agent = may.Services.GetRequiredService<BudgetAgent>();
        await PayAsync(may, year, food.Id, member, 2, 3200m, 3, 3200m, 4, 3200m);

        await StartAsync(client, year);
        await agent.WhenIdleAsync(year);
        AgentRunDto first = agent.LastRun(year).ShouldNotBeNull();
        ProposalDto suggestion = (await ListAsync(client, year)).Single(p => p.Suggestion?.Trigger == SuggestionTrigger.NetFollow);
        AgentStatusDto status = (await client.GetFromJsonAsync<AgentStatusDto>($"/api/budgets/{year}/agent/status", Json, Cancellation)).ShouldNotBeNull();

        first.Outcome.ShouldBe(AgentRunOutcome.Completed);
        first.Created.ShouldBe(2);
        suggestion.Suggestion!.Reason.ShouldBe("Food is paid at about R3 200.");
        suggestion.Suggestion.LineId.ShouldBe(food.Id);
        suggestion.Name.ShouldBe("Follow Food at R3 200");
        suggestion.Changes.ShouldHaveSingleItem().Amount.ShouldBe(3200m);
        status.OpenSuggestions.ShouldBe(2);

        // The same candidate again changes nothing
        await StartAsync(client, year);
        await agent.WhenIdleAsync(year);
        AgentRunDto again = agent.LastRun(year).ShouldNotBeNull();
        again.Created.ShouldBe(0);
        again.Replaced.ShouldBe(0);

        // The figures moved, so the open suggestion is replaced and keeps its ID
        await PayAsync(may, year, food.Id, member, 4, 300m);
        await StartAsync(client, year);
        await agent.WhenIdleAsync(year);
        agent.LastRun(year)!.Replaced.ShouldBe(2);
        ProposalDto replaced = (await ListAsync(client, year)).Single(p => p.Suggestion?.Trigger == SuggestionTrigger.NetFollow);
        replaced.Id.ShouldBe(suggestion.Id);
        replaced.Name.ShouldBe("Follow Food at R3 300");

        // A dismissed suggestion is remembered, so the next run doesn't make it again
        (await client.DeleteAsync($"/api/budgets/{year}/proposals/{suggestion.Id}", Cancellation)).EnsureSuccessStatusCode();
        await StartAsync(client, year);
        await agent.WhenIdleAsync(year);
        agent.LastRun(year)!.Created.ShouldBe(0);
        (await ListAsync(client, year)).ShouldNotContain(p => p.Suggestion != null && p.Suggestion.Trigger == SuggestionTrigger.NetFollow);
        (await client.GetFromJsonAsync<AgentStatusDto>($"/api/budgets/{year}/agent/status", Json, Cancellation))!.OpenSuggestions.ShouldBe(1);
    }

    [Test]
    public async Task ACandidateTheCheckRefusedIsNotPublishedAndTheAgentCanCorrectItself()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        AnalysisChat chat = new(propose: calls => calls switch
        {
            1 => new FunctionCallContent("2", "cut_line", new Dictionary<string, object?>
            {
                ["line"] = "L1",
                ["fromMonth"] = 6,
                ["amount"] = 1000m,
                ["reason"] = "Food could go down."
            }),
            2 => new FunctionCallContent("3", "follow_line", new Dictionary<string, object?>
            {
                ["line"] = "L1",
                ["fromMonth"] = 6,
                ["reason"] = "Food is paid at R3 000."
            }),
            _ => null
        });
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

        IReadOnlyList<ProposalDto> suggestions = [.. (await ListAsync(client, year)).Where(p => p.Suggestion is not null)];
        suggestions.Select(p => p.Suggestion!.Trigger).ShouldBe([SuggestionTrigger.VariableOverTrend, SuggestionTrigger.NetFollow], ignoreOrder: true);
        suggestions.ShouldNotContain(p => p.Suggestion!.Trigger == SuggestionTrigger.NetCut);
    }

    [Test]
    public async Task WithTheModelDownARunMakesTheFollowSuggestionsAndDoesNotAskTheModel()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        AnalysisChat chat = new();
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
    public async Task WithTheModelDownTheProblemsAreQueuedAndTheNextRunThatGetsThroughTakesThemOff()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        ToggledModelProbe probe = new() { Available = false };
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero),
            services =>
            {
                ModelIs(services, available: true);
                services.RemoveAll<IModelProbe>();
                services.AddSingleton<IModelProbe>(probe);
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        BudgetAgent agent = may.Services.GetRequiredService<BudgetAgent>();
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        await StartAsync(client, year);
        await agent.WhenIdleAsync(year);

        // The follow suggestion is made, and the net that goes negative waits for the model
        AgentStatusDto waiting = await StatusAsync(client, year);
        waiting.OpenSuggestions.ShouldBe(1);
        waiting.ModelAvailable.ShouldBeFalse();
        waiting.QueuedProblems.ShouldNotBeEmpty();
        waiting.QueuedProblems.ShouldAllBe(p => p.Reason == ModelPassFailure.Unavailable);
        waiting.QueuedProblems.ShouldContain(p => p.Net == YearNets.HouseholdName && p.Month == 5);

        // Down again: the same problems wait, not twice as many
        await StartAsync(client, year);
        await agent.WhenIdleAsync(year);
        (await StatusAsync(client, year)).QueuedProblems.Count.ShouldBe(waiting.QueuedProblems.Count);

        // The model is back, so the next run picks them up
        probe.Available = true;
        await StartAsync(client, year);
        await agent.WhenIdleAsync(year);
        (await StatusAsync(client, year)).QueuedProblems.ShouldBeEmpty();
    }

    [Test]
    public async Task WhenAPassFailsTheProblemsAreQueuedWithWhyAndTheFollowSuggestionsStay()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero),
            services =>
            {
                ModelIs(services, available: true);
                UseChat(services, new AnalysisChat(answer: _ => "not json"));
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        await StartAsync(client, year);
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);

        AgentStatusDto status = await StatusAsync(client, year);
        status.ModelAvailable.ShouldBeTrue();
        status.OpenSuggestions.ShouldBe(1);
        status.QueuedProblems.ShouldNotBeEmpty();
        status.QueuedProblems.ShouldAllBe(p => p.Reason == ModelPassFailure.Invalid);
    }

    [Test]
    public async Task ARunTimeoutDuringTheModelPassesQueuesTheProblemsAsTimedOutAndTheFollowSuggestionsStay()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        FakeTimeProvider clock = new(new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        HangingChat chat = new();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            configureServices: services =>
            {
                ModelIs(services, available: true);
                UseChat(services, chat);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        BudgetAgent agent = may.Services.GetRequiredService<BudgetAgent>();
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        await StartAsync(client, year);
        await chat.Called.Task.WaitAsync(WaitLimit, Cancellation);
        clock.Advance(TimeSpan.FromMinutes(30));
        await agent.WhenIdleAsync(year).WaitAsync(WaitLimit, Cancellation);

        agent.LastRun(year)!.Outcome.ShouldBe(AgentRunOutcome.TimedOut);
        AgentStatusDto status = await StatusAsync(client, year);
        status.OpenSuggestions.ShouldBe(1);
        status.QueuedProblems.ShouldNotBeEmpty();
        status.QueuedProblems.ShouldAllBe(p => p.Reason == ModelPassFailure.TimedOut);
        status.QueuedProblems.ShouldContain(p => p.Net == YearNets.HouseholdName && p.Month == 5);
    }

    [Test]
    public async Task AnUnexpectedErrorInTheModelPassesLeavesTheFollowSuggestionsAndTheRunCompleted()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero),
            services =>
            {
                ModelIs(services, available: true);
                services.RemoveAll<IModelProbe>();
                services.AddSingleton<IModelProbe>(new ThrowingModelProbe());
            });
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        await StartAsync(client, year);
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year);

        AgentRunDto run = may.Services.GetRequiredService<BudgetAgent>().LastRun(year).ShouldNotBeNull();
        run.Outcome.ShouldBe(AgentRunOutcome.Completed);
        run.Created.ShouldBe(1);
        (await ListAsync(client, year)).ShouldContain(p => p.Suggestion != null);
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
        await may.Services.GetRequiredService<BudgetAgent>().WhenIdleAsync(year).WaitAsync(WaitLimit, Cancellation);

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

    private static async Task<IReadOnlyList<ProposalDto>> ListAsync(HttpClient client, int year) =>
        (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>($"/api/budgets/{year}/proposals", Json, Cancellation)).ShouldNotBeNull();

    private static async Task<AgentStatusDto> StatusAsync(HttpClient client, int year) =>
        (await client.GetFromJsonAsync<AgentStatusDto>($"/api/budgets/{year}/agent/status", Json, Cancellation)).ShouldNotBeNull();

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
        UseChat(services, new AnalysisChat());
    }

    private static void UseChat(IServiceCollection services, IChatClient chat)
    {
        services.RemoveAll<IChatClient>();
        services.AddSingleton(chat);
    }

    private sealed class HangingChat : IChatClient
    {
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Called.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);

            throw new InvalidOperationException("Unreachable.");
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class ToggledModelProbe : IModelProbe
    {
        public volatile bool Available;

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(Available);
    }

    private sealed class ThrowingModelProbe : IModelProbe
    {
        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("The probe broke.");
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

        /// <summary>
        /// Waits, for a bounded time, until the runner has been called the given number of times.
        /// </summary>
        public async Task WaitForCallsAsync(int calls)
        {
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
            limit.CancelAfter(WaitLimit);
            while (Calls < calls)
            {
                await Task.Delay(10, limit.Token);
            }
        }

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
