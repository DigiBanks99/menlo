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
/// <c>GET /api/budgets/{year}/plan?proposals={id},{id}</c>: previewing switched-on proposals, against a real PostgreSQL
/// database, with the current month pinned to May of the budget's year. A preview is worked out in memory and never
/// stored, and a proposal that clashes with one switched on before it is reported as blocked.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPlanPreviewEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ASwitchedOnProposalIsPreviewedWithTheOldAmountsAndNothingIsStored()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        string before = await client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);

        PlanDto preview = await PreviewAsync(client, year, s.Proposal.Id);
        string after = await client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);
        Line stored = await StoredLineAsync(factory, year, s.Water.Id);

        PlanLineDto water = LineIn(preview, s.Water.Id);
        ItShouldReportTheProposalApplied();
        ItShouldPlanTheProposedAmountsFromJune();
        ItShouldGiveTheOldAmountsToStrikeThrough();
        ItShouldMarkTheProposedMonths();
        ItShouldLeaveTheOtherLinesAlone();
        ItShouldStoreNothing();

        void ItShouldReportTheProposalApplied() => preview.Proposals.ShouldNotBeNull().ShouldHaveSingleItem()
            .ShouldBe(new PreviewProposalDto(s.Proposal.Id, "Move to the new school", Blocked: false, Conflict: null));

        void ItShouldPlanTheProposedAmountsFromJune()
        {
            water.Months.ShouldBe([0m, 0m, 0m, 0m, 500m, 900m, 900m, 900m, 900m, 900m, 900m, 900m]);
            water.Total.ShouldBe(500m + (7 * 900m));
        }

        void ItShouldGiveTheOldAmountsToStrikeThrough() =>
            water.StoredMonths.ShouldBe([0m, 0m, 0m, 0m, 500m, 500m, 500m, 500m, 500m, 500m, 500m, 500m]);

        void ItShouldMarkTheProposedMonths()
        {
            water.MonthLayers.ShouldNotBeNull().Where(m => m.Proposed).Select(m => m.Month).ShouldBe([6, 7, 8, 9, 10, 11, 12]);
            water.MonthLayers![5].Layers.ShouldBe(["Baseline"]);
        }

        void ItShouldLeaveTheOtherLinesAlone() => LineIn(preview, s.Service.Id).StoredMonths.ShouldBeNull();

        void ItShouldStoreNothing()
        {
            after.ShouldBe(before);
            stored.Changes.Select(c => (c.Month, c.Amount.Amount)).ShouldBe([(5, 500m)]);
            stored.PlannedAmounts.Where(p => p.Month >= 6).ShouldAllBe(p => p.Amount.Amount == 500m);
        }
    }

    [Test]
    public async Task ThePlanWithoutProposalsIsNotAPreview()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        PlanDto plain = await GetAsync(client, $"/api/budgets/{year}/plan");
        PlanDto empty = await GetAsync(client, $"/api/budgets/{year}/plan?proposals=");

        foreach (PlanDto plan in new[] { plain, empty })
        {
            plan.Proposals.ShouldBeNull();
            PlanLineDto water = LineIn(plan, s.Water.Id);
            water.StoredMonths.ShouldBeNull();
            water.Months[5].ShouldBe(500m);
            water.MonthLayers.ShouldNotBeNull().ShouldAllBe(m => !m.Proposed);
        }
    }

    [Test]
    public async Task TwoProposalsThatChangeTheSameLineInTheSameMonthsConflict()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalDto lower = await CreatedAsync(client, year, "Lower water");
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        await StagedAsync(client, year, lower.Id, Dated(s.Water.Id, 9, 400m));

        PlanDto preview = await PreviewAsync(client, year, s.Proposal.Id, lower.Id);

        IReadOnlyList<PreviewProposalDto> proposals = preview.Proposals.ShouldNotBeNull();
        ItShouldApplyTheFirst();
        ItShouldBlockTheSecondNamingTheFirstAndTheLine();
        ItShouldLeaveTheBlockedChangeOut();

        void ItShouldApplyTheFirst() => proposals[0].ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(s.Proposal.Id),
            p => p.Blocked.ShouldBeFalse(),
            p => p.Conflict.ShouldBeNull());

        void ItShouldBlockTheSecondNamingTheFirstAndTheLine() => proposals[1].ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(lower.Id),
            p => p.Name.ShouldBe("Lower water"),
            p => p.Blocked.ShouldBeTrue(),
            p => p.Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
                c => c.ProposalId.ShouldBe(s.Proposal.Id),
                c => c.ProposalName.ShouldBe("Move to the new school"),
                c => c.LineId.ShouldBe(s.Water.Id),
                c => c.LineName.ShouldBe("Water"),
                c => c.Months.ShouldBe([9, 10, 11, 12])));

        void ItShouldLeaveTheBlockedChangeOut() => LineIn(preview, s.Water.Id).Months.Skip(8).ShouldAllBe(m => m == 900m);
    }

    [Test]
    public async Task TwoProposalsThatChangeDifferentLinesAreBothApplied()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalDto service = await CreatedAsync(client, year, "Service the car");
        await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, s.School.Id, percent: 10m));
        await StagedAsync(client, year, service.Id, EventAmount(s.Service.Id, 9, 2400m));

        PlanDto preview = await PreviewAsync(client, year, s.Proposal.Id, service.Id);

        preview.Proposals.ShouldNotBeNull().ShouldAllBe(p => !p.Blocked);
        LineIn(preview, s.Water.Id).Months.Skip(4).ShouldBe([500m, 500m, 500m, 550m, 550m, 550m, 550m, 550m]);
        LineIn(preview, s.Water.Id).MonthLayers![7].Layers.ShouldBe(["Baseline", "ConditionalChange"]);
        LineIn(preview, s.Service.Id).Months.ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]);
        LineIn(preview, s.Service.Id).MonthLayers![8].ShouldSatisfyAllConditions(
            m => m.Layers.ShouldBe(["Event"]),
            m => m.Proposed.ShouldBeTrue());
    }

    [Test]
    public async Task ANewLineIsPreviewedInItsCategory()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto gym = await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "Gym"));
        await StagedAsync(client, year, s.Proposal.Id, Dated(gym.LineId!.Value, 7, 450m));

        PlanDto preview = await PreviewAsync(client, year, s.Proposal.Id);
        PlanDto plan = await GetAsync(client, $"/api/budgets/{year}/plan");

        PlanCategoryDto home = preview.Categories.Single(c => c.Id == s.Home.Id);
        home.Lines.Select(l => l.Name).ShouldBe(["Car service", "Gym", "Water"]);
        home.Lines.Single(l => l.Name == "Gym").ShouldSatisfyAllConditions(
            l => l.Id.ShouldBe(gym.LineId!.Value),
            l => l.ProposalId.ShouldBe(s.Proposal.Id),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.LineType.ShouldBe(LineType.Fixed),
            l => l.Months.ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 450m, 450m, 450m, 450m, 450m, 450m]),
            l => l.Total.ShouldBe(6 * 450m),
            l => l.StoredMonths.ShouldNotBeNull().ShouldAllBe(m => m == 0m),
            l => l.YearlyChanges.ShouldNotBeNull().ShouldBeEmpty(),
            l => l.MonthLayers.ShouldNotBeNull()[6].Layers.ShouldBe(["Baseline"]));
        plan.Categories.SelectMany(c => c.Lines).ShouldNotContain(l => l.Name == "Gym");
    }

    [Test]
    public async Task APreviewIsRefusedForAProposalItCannotFind()
    {
        int year = TestYears.NextWithTheYearAfter();
        int noBudgetYear = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year + 1), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage unknown = await client.GetAsync($"/api/budgets/{year}/plan?proposals={s.Proposal.Id},{Guid.NewGuid()}", Cancellation);
        HttpResponseMessage anotherYear = await client.GetAsync($"/api/budgets/{year + 1}/plan?proposals={s.Proposal.Id}", Cancellation);
        HttpResponseMessage noBudget = await client.GetAsync($"/api/budgets/{noBudgetYear}/plan?proposals={s.Proposal.Id}", Cancellation);
        HttpResponseMessage malformed = await client.GetAsync($"/api/budgets/{year}/plan?proposals={s.Proposal.Id},not-a-guid", Cancellation);

        (await CodeAsync(unknown)).ShouldBe("404 Budget.ProposalNotFound");
        (await CodeAsync(anotherYear)).ShouldBe("404 Budget.ProposalNotFound");
        (await CodeAsync(noBudget)).ShouldBe("404 Budget.NotFound");
        (await CodeAsync(malformed)).ShouldBe("400 Budget.InvalidProposalId");
    }

    [Test]
    public async Task APreviewAnswers404WhileTheBudgetFeatureIsOff()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" },
            MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/plan?proposals={Guid.NewGuid()}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---- requests

    private static StageProposalChangeRequest Dated(Guid lineId, int month, decimal amount) =>
        new(ProposalChangeKind.DatedChange, lineId, month, amount);

    private static StageProposalChangeRequest EventAmount(Guid lineId, int month, decimal amount) =>
        new(ProposalChangeKind.EventAmount, lineId, month, amount);

    private static StageProposalChangeRequest Conditional(Guid lineId, Guid triggerId, decimal percent) =>
        new(ProposalChangeKind.ConditionalChange, lineId, Percent: percent, TriggerId: triggerId);

    private static StageProposalChangeRequest NewLine(Setup s, string name) =>
        new(
            ProposalChangeKind.NewLine,
            Line: new AddLineRequest(
                s.Home.Id,
                name,
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(s.Member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)));

    // ---- helpers

    private static PlanLineDto LineIn(PlanDto plan, Guid lineId) =>
        plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId);

    private static Task<PlanDto> PreviewAsync(HttpClient client, int year, params Guid[] proposals) =>
        GetAsync(client, $"/api/budgets/{year}/plan?proposals={string.Join(',', proposals)}");

    private static async Task<PlanDto> GetAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Cancellation));
        return (await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<string> CodeAsync(HttpResponseMessage response)
    {
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return $"{(int)response.StatusCode} {body.RootElement.GetProperty("code").GetString()}";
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

    private static async Task<Line> StoredLineAsync(PostgresTestWebApplicationFactory factory, int year, Guid lineId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
        return budget.Lines.Single(l => l.Id.Value == lineId);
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
            displayName: "Preview Member");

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
