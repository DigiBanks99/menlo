using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>POST /api/budgets/{year}/proposals/{id}/commit</c>, against a real PostgreSQL database, with the current month
/// pinned to May of the budget's year: every change is applied from the current month as one commit, the proposal is
/// deleted, and the answer is the recalculated plan.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetProposalCommitEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task EveryChangeIsAppliedFromTheCurrentMonthAndTheProposalIsDeleted()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 3, 900m));
        await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, s.School.Id, percent: 10m));
        await StagedAsync(client, year, s.Proposal.Id, EventAmount(s.Service.Id, 9, 2400m));
        ProposalChangeDto gym = await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "Gym"));
        await StagedAsync(client, year, s.Proposal.Id, Dated(gym.LineId!.Value, 6, 450m));

        HttpResponseMessage response = await CommitAsync(client, year, s.Proposal.Id);
        PlanDto? answered = await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);
        IReadOnlyList<ProposalDto> proposals = await ListAsync(client, year);
        BudgetAggregate stored = await StoredBudgetAsync(factory, year);

        ItShouldAnswerOkWithTheRecalculatedPlan();
        ItShouldApplyTheDatedChangeFromTheCurrentMonth();
        ItShouldAddTheConditionalChange();
        ItShouldSetTheEventAmount();
        ItShouldAddTheNewLineWithItsChange();
        ItShouldDeleteTheProposalAndItsChanges();

        void ItShouldAnswerOkWithTheRecalculatedPlan()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            JsonSerializer.Serialize(answered, Json).ShouldBe(JsonSerializer.Serialize(plan, Json));
            plan.Proposals.ShouldBeNull();
        }

        void ItShouldApplyTheDatedChangeFromTheCurrentMonth()
        {
            Months(plan, s.Water.Id).ShouldBe([0m, 0m, 0m, 0m, 900m, 900m, 900m, 990m, 990m, 990m, 990m, 990m]);
            stored.Lines.Single(l => l.Id.Value == s.Water.Id).Changes
                .Select(c => (c.Month, c.Amount.Amount)).ShouldBe([(5, 900m)]);
        }

        void ItShouldAddTheConditionalChange() =>
            Line(plan, s.Water.Id).ConditionalChanges.ShouldNotBeNull().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                c => c.TriggerId.ShouldBe(s.School.Id),
                c => c.Percent.ShouldBe(10m));

        void ItShouldSetTheEventAmount() =>
            Months(plan, s.Service.Id).ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]);

        void ItShouldAddTheNewLineWithItsChange()
        {
            PlanLineDto added = plan.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Gym");
            added.ShouldSatisfyAllConditions(
                l => l.Id.ShouldNotBe(gym.Id),
                l => l.ProposalId.ShouldBeNull(),
                l => l.LineType.ShouldBe(LineType.Fixed),
                l => l.Months.ShouldBe([0m, 0m, 0m, 0m, 0m, 450m, 450m, 450m, 450m, 450m, 450m, 450m]));
            Line line = stored.Lines.Single(l => l.Id.Value == added.Id);
            line.ShouldSatisfyAllConditions(
                l => l.CategoryId.Value.ShouldBe(s.Home.Id),
                l => l.Payers.ShouldHaveSingleItem().UserId.ShouldBe(s.Member.Id),
                l => l.CanBeCut.ShouldBeTrue());
        }

        void ItShouldDeleteTheProposalAndItsChanges()
        {
            proposals.ShouldBeEmpty();
            stored.Proposals.ShouldBeEmpty();
        }
    }

    [Test]
    public async Task ACommitPlansWhatThePreviewShowed()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 7, 650m));
        await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, s.School.Id, amount: 25m));
        await StagedAsync(client, year, s.Proposal.Id, EventAmount(s.Service.Id, 11, 3100m));
        PlanDto preview = await GetPlanAsync(client, year, s.Proposal.Id);

        PlanDto committed = await CommittedAsync(client, year, s.Proposal.Id);

        foreach (Guid lineId in new[] { s.Water.Id, s.Service.Id })
        {
            Months(committed, lineId).ShouldBe(Months(preview, lineId));
        }
    }

    [Test]
    public async Task OtherProposalsStayAndCanStillBeSwitchedOn()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalDto solar = await CreatedAsync(client, year, "Solar panels");
        await StagedAsync(client, year, solar.Id, Dated(s.Water.Id, 8, 300m));
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        await CommittedAsync(client, year, s.Proposal.Id);
        IReadOnlyList<ProposalDto> proposals = await ListAsync(client, year);
        PlanDto preview = await GetPlanAsync(client, year, solar.Id);

        proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(solar.Id),
            p => p.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Amount.ShouldBe(300m));
        Months(preview, s.Water.Id).ShouldBe([0m, 0m, 0m, 0m, 500m, 900m, 900m, 300m, 300m, 300m, 300m, 300m]);
        preview.Proposals.ShouldNotBeNull().ShouldHaveSingleItem().Blocked.ShouldBeFalse();
    }

    [Test]
    public async Task AChangeThatNoLongerFitsItsLineAnswers422AndNothingChanges()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        await StagedAsync(client, year, s.Proposal.Id, EventAmount(s.Service.Id, 9, 2400m));
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        (await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/lines/{s.Service.Id}",
            new EditLineRequest(LineType: LineType.Fixed),
            Cancellation)).EnsureSuccessStatusCode();
        PlanDto before = await GetPlanAsync(client, year);

        HttpResponseMessage response = await CommitAsync(client, year, s.Proposal.Id);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        PlanDto after = await GetPlanAsync(client, year);
        IReadOnlyList<ProposalDto> proposals = await ListAsync(client, year);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotAnEventLine");
        JsonSerializer.Serialize(after, Json).ShouldBe(JsonSerializer.Serialize(before, Json));
        proposals.ShouldHaveSingleItem().Changes.ShouldNotBeNull().Count.ShouldBe(2);
    }

    [Test]
    public async Task AMissingYearOrProposalAnswers404WithAProblem()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid missing = Guid.NewGuid();
        HttpResponseMessage noBudget = await CommitAsync(client, year, missing);
        Setup s = await SetUpAsync(factory, client, year);

        HttpResponseMessage noProposal = await CommitAsync(client, year, missing);
        HttpResponseMessage wrongYear = await CommitAsync(client, year + 1, s.Proposal.Id);
        HttpResponseMessage malformed = await client.PostAsync(
            $"/api/budgets/{year}/proposals/not-a-guid/commit", null, Cancellation);
        HttpResponseMessage first = await CommitAsync(client, year, s.Proposal.Id);
        HttpResponseMessage second = await CommitAsync(client, year, s.Proposal.Id);
        using JsonDocument noBudgetProblem = JsonDocument.Parse(await noBudget.Content.ReadAsStringAsync(Cancellation));
        using JsonDocument noProposalProblem = JsonDocument.Parse(await noProposal.Content.ReadAsStringAsync(Cancellation));

        new[] { noBudget, noProposal, wrongYear, malformed, second }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        noBudgetProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound");
        noProposalProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.ProposalNotFound");
    }

    [Test]
    public async Task TheCommitEndpointAnswers404WhileTheBudgetFeatureIsOff()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" },
            MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await CommitAsync(client, year, Guid.NewGuid());

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---- requests

    private static StageProposalChangeRequest Dated(Guid lineId, int month, decimal amount) =>
        new(ProposalChangeKind.DatedChange, lineId, month, amount);

    private static StageProposalChangeRequest EventAmount(Guid lineId, int month, decimal amount) =>
        new(ProposalChangeKind.EventAmount, lineId, month, amount);

    private static StageProposalChangeRequest Conditional(Guid lineId, Guid triggerId, decimal? percent = null, decimal? amount = null) =>
        new(ProposalChangeKind.ConditionalChange, lineId, Amount: amount, Percent: percent, TriggerId: triggerId);

    private static StageProposalChangeRequest NewLine(Setup s, string name) =>
        new(
            ProposalChangeKind.NewLine,
            Line: new AddLineRequest(
                s.Home.Id,
                name,
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(s.Member.Id.Value, 100)],
                new BeneficiaryDto(Household: true),
                CanBeCut: true));

    // ---- helpers

    private static PlanLineDto Line(PlanDto plan, Guid lineId) =>
        plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId);

    private static decimal[] Months(PlanDto plan, Guid lineId) => [.. Line(plan, lineId).Months];

    private static Task<HttpResponseMessage> CommitAsync(HttpClient client, int year, Guid proposalId) =>
        client.PostAsync($"/api/budgets/{year}/proposals/{proposalId}/commit", null, Cancellation);

    private static async Task<PlanDto> CommittedAsync(HttpClient client, int year, Guid proposalId)
    {
        HttpResponseMessage response = await CommitAsync(client, year, proposalId);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Cancellation));
        return (await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<ProposalChangeDto> StagedAsync(HttpClient client, int year, Guid proposalId, StageProposalChangeRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/proposals/{proposalId}/changes", request, Json, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Cancellation));
        return (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<ProposalDto> CreatedAsync(HttpClient client, int year, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/proposals", new CreateProposalRequest(name), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<IReadOnlyList<ProposalDto>> ListAsync(HttpClient client, int year) =>
        (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>($"/api/budgets/{year}/proposals", Json, Cancellation))
            .ShouldNotBeNull();

    private static async Task<PlanDto> GetPlanAsync(HttpClient client, int year, Guid? proposalId = null)
    {
        string query = proposalId is { } id ? $"?proposals={id}" : string.Empty;
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/plan{query}", Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<BudgetAggregate> StoredBudgetAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
    }

    private static async Task<Setup> SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Proposal Commit Member");

        LineDto water = await AddLineAsync(client, year, home.Id, member, "Water", LineType.Fixed);
        LineDto service = await AddLineAsync(client, year, home.Id, member, "Car service", LineType.Event);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(5, [new LineAmountDto(water.Id, 500m)]),
            Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage triggerResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/triggers", new AddTriggerRequest("New school", 8), Cancellation);
        triggerResponse.EnsureSuccessStatusCode();
        TriggerDto school = (await triggerResponse.Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation)).ShouldNotBeNull();
        ProposalDto proposal = await CreatedAsync(client, year, "Move to the new school");

        return new Setup(home, water, service, school, proposal, member);
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, Guid categoryId, User member, string name, LineType lineType)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                categoryId,
                name,
                LineDirection.Expense,
                lineType,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private sealed record Setup(CategoryDto Home, LineDto Water, LineDto Service, TriggerDto School, ProposalDto Proposal, User Member);
}
