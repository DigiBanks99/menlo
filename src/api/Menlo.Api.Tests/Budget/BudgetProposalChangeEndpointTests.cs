using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>POST /api/budgets/{year}/proposals/{id}/changes</c> and <c>DELETE …/changes/{changeId}</c>, and how the changes
/// show in the proposal list, against a real PostgreSQL database, with the current month pinned to May of the budget's
/// year. A staged change never touches the plan.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetProposalChangeEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ADatedChangeIsStagedAndShownInTheProposalWhileThePlanStays()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        PlanDto planBefore = await GetPlanAsync(client, year);

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        ProposalChangeDto? staged = await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation);
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto planAfter = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, s.Water.Id);

        ItShouldAnswerCreatedWithTheChange();
        ItShouldPointToTheChange();
        ItShouldShowItInTheProposal();
        ItShouldLeaveThePlanAsItWas();

        void ItShouldAnswerCreatedWithTheChange() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPointToTheChange() => response.Headers.Location.ShouldBe(
            new Uri($"/api/budgets/{year}/proposals/{s.Proposal.Id}/changes/{staged!.Id}", UriKind.Relative));

        void ItShouldShowItInTheProposal()
        {
            staged.ShouldNotBeNull().ShouldSatisfyAllConditions(
                c => c.Kind.ShouldBe(ProposalChangeKind.DatedChange),
                c => c.LineId.ShouldBe(s.Water.Id),
                c => c.Month.ShouldBe(6),
                c => c.Amount.ShouldBe(900m),
                c => c.Percent.ShouldBeNull(),
                c => c.TriggerId.ShouldBeNull(),
                c => c.Line.ShouldBeNull());
            listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(staged);
        }

        void ItShouldLeaveThePlanAsItWas()
        {
            planAfter.ShouldBe(planBefore, new PlanComparer());
            stored.Changes.Select(c => (c.Month, c.Amount.Amount)).ShouldBe([(5, 500m)]);
        }
    }

    [Test]
    public async Task AnEventAmountIsStagedAndTheEventLineStillPlansR0()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, EventAmount(s.Service.Id, 9, 2400m));
        ProposalChangeDto? staged = await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        staged.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.EventAmount),
            c => c.LineId.ShouldBe(s.Service.Id),
            c => c.Month.ShouldBe(9),
            c => c.Amount.ShouldBe(2400m));
        plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Service.Id).Months.ShouldAllBe(m => m == 0m);
    }

    [Test]
    public async Task AConditionalChangeIsStagedByPercentOrByAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);

        ProposalChangeDto byPercent = await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, s.School.Id, percent: 10m));
        ProposalChangeDto byAmount = await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, s.School.Id, amount: -50m));
        PlanDto plan = await GetPlanAsync(client, year);

        byPercent.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.ConditionalChange),
            c => c.TriggerId.ShouldBe(s.School.Id),
            c => c.Percent.ShouldBe(10m),
            c => c.Amount.ShouldBeNull());
        byAmount.ShouldSatisfyAllConditions(c => c.Amount.ShouldBe(-50m), c => c.Percent.ShouldBeNull());
        (plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id).ConditionalChanges ?? []).ShouldBeEmpty();
    }

    [Test]
    public async Task ANewLineIsStagedAndShownButNeverAddedToThePlan()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);

        ProposalChangeDto gym = await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "  Gym "));
        ProposalChangeDto dated = await StagedAsync(client, year, s.Proposal.Id, Dated(gym.LineId!.Value, 6, 450m));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto plan = await GetPlanAsync(client, year);

        gym.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.NewLine),
            c => c.LineId.ShouldBe(gym.Id),
            c => c.Line.ShouldNotBeNull().ShouldSatisfyAllConditions(
                l => l.Name.ShouldBe("Gym"),
                l => l.CategoryId.ShouldBe(s.Home.Id),
                l => l.Direction.ShouldBe(LineDirection.Expense),
                l => l.LineType.ShouldBe(LineType.Fixed),
                l => l.Payers.ShouldBe([new PayerDto(s.Member.Id.Value, 100)]),
                l => l.Beneficiary.ShouldBe(new BeneficiaryDto(Household: true)),
                l => l.CanBeCut.ShouldBeTrue()));
        dated.LineId.ShouldBe(gym.Id);
        listed.Changes.ShouldNotBeNull().Select(c => c.Id).ShouldBe([gym.Id, dated.Id]);
        plan.Categories.SelectMany(c => c.Lines).Select(l => l.Name).Order().ShouldBe(["Car service", "Water"]);
    }

    [Test]
    public async Task TheListShowsEachProposalsOwnChangesInTheOrderTheyWereStaged()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalDto other = await CreatedAsync(client, year, "Zebra");
        ProposalChangeDto a = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 9, 100m));
        ProposalChangeDto b = await StagedAsync(client, year, other.Id, Dated(s.Water.Id, 6, 200m));
        ProposalChangeDto c = await StagedAsync(client, year, s.Proposal.Id, EventAmount(s.Service.Id, 7, 300m));
        ProposalChangeDto d = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 400m));

        IReadOnlyList<ProposalDto> listed = (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year}/proposals", Json, Cancellation)).ShouldNotBeNull();

        listed.Single(p => p.Id == s.Proposal.Id).Changes.ShouldNotBeNull().Select(x => x.Id).ShouldBe([a.Id, c.Id, d.Id]);
        listed.Single(p => p.Id == other.Id).Changes.ShouldNotBeNull().Select(x => x.Id).ShouldBe([b.Id]);
    }

    [Test]
    public async Task AProposalWithNoChangesListsAnEmptyList()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);

        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);

        listed.Changes.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Test]
    public async Task StagingTheSameLineAndMonthAgainShowsOneChangeWithTheNewAmount()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto first = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        ProposalChangeDto again = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 950m));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);

        again.Id.ShouldBe(first.Id);
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Amount.ShouldBe(950m);
    }

    [Test]
    public async Task ADatedChangeBeforeTheCurrentMonthIsStagedAsGiven()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);

        ProposalChangeDto staged = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 2, 900m));

        staged.Month.ShouldBe(2);
    }

    [Test]
    public async Task AnEditedChangeKeepsItsPlaceAndWhatIsLeftOutAndThePlanStays()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        User other = await OtherMemberAsync(factory);
        ProposalChangeDto dated = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        ProposalChangeDto rise = await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, s.School.Id, percent: 10m));
        ProposalChangeDto payers = await StagedAsync(client, year, s.Proposal.Id, WhoPays(s.Water.Id, 7, [new PayerDto(s.Member.Id.Value, 100)]));
        ProposalChangeDto line = await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "Lessons"));
        ProposalChangeDto follow = await StagedAsync(client, year, s.Proposal.Id, Follow(line.LineId, 10m, s.Water.Id));
        ProposalChangeDto trigger = await StagedAsync(client, year, s.Proposal.Id, NewTrigger("New job", 9));
        ProposalChangeDto share = await StagedAsync(client, year, s.Proposal.Id, RentalShare(s.Water.Id, (await AddRentalUnitAsync(client)).Id, 6, 40m));
        PlanDto planBefore = await GetPlanAsync(client, year);
        PayerDto[] half = [new(s.Member.Id.Value, 50), new(other.Id.Value, 50)];

        HttpResponseMessage response = await EditAsync(client, year, s.Proposal.Id, dated.Id, new { month = 8 });
        ProposalChangeDto edited = (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
        foreach ((Guid id, object body) in new (Guid, object)[]
        {
            (rise.Id, new { amount = -25.5m }),
            (payers.Id, new { payers = half }),
            (line.Id, new { line = new { name = "Music", lineType = "variable", payers = half, beneficiary = new { memberId = other.Id.Value } } }),
            (follow.Id, new { percentage = (object?)null }),
            (trigger.Id, new { name = "Better job" }),
            (share.Id, new { percent = 25m })
        })
        {
            HttpResponseMessage answer = await EditAsync(client, year, s.Proposal.Id, id, body);
            answer.StatusCode.ShouldBe(HttpStatusCode.OK, await answer.Content.ReadAsStringAsync(Cancellation));
        }

        IReadOnlyList<ProposalChangeDto> listed = (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldNotBeNull();
        PlanDto planAfter = await GetPlanAsync(client, year);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        edited.ShouldBe(dated with { Month = 8 });
        listed.Select(c => c.Id).ShouldBe([dated.Id, rise.Id, payers.Id, line.Id, follow.Id, trigger.Id, share.Id]);
        listed[0].ShouldBe(edited);
        listed[1].ShouldBe(rise with { Percent = null, Amount = -25.5m });
        listed[2].Payers.ShouldNotBeNull().ShouldBe(half, ignoreOrder: true);
        listed[3].Line.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.Name.ShouldBe("Music"),
            l => l.LineType.ShouldBe(LineType.Variable),
            l => l.Payers.ShouldBe(half, ignoreOrder: true),
            l => l.Beneficiary.MemberId.ShouldBe(other.Id.Value));
        listed[4].Percentage.ShouldBeNull();
        listed[5].ShouldBe(trigger with { Name = "Better job" });
        listed[6].ShouldBe(share with { Percent = 25m });
        planAfter.ShouldBe(planBefore, new PlanComparer());
    }

    [Test]
    public async Task ARefusedEditAnswersAsStagingDoesAndChangesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid missing = Guid.NewGuid();
        HttpResponseMessage noBudget = await EditAsync(client, year, missing, missing, new { month = 8 });
        Setup s = await SetUpAsync(factory, client, year);
        Guid proposal = s.Proposal.Id;
        Guid dated = (await StagedAsync(client, year, proposal, Dated(s.Water.Id, 6, 900m))).Id;
        await StagedAsync(client, year, proposal, Dated(s.Water.Id, 9, 950m));
        Guid single = (await StagedAsync(client, year, proposal, Override(s.Water.Id, 6, 900m))).Id;
        Guid line = (await StagedAsync(client, year, proposal, NewLine(s, "Lessons"))).Id;
        Guid follow = (await StagedAsync(client, year, proposal, Follow(line, 10m, s.Water.Id))).Id;
        HttpResponseMessage overridden = await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{s.Water.Id}/overrides/11", new OverrideRequest(5m), Cancellation);
        overridden.EnsureSuccessStatusCode();
        Guid removal = (await StagedAsync(client, year, proposal, Removal(s.Water.Id, new(ProposalChangeKind.Override, 11)))).Id;
        string before = JsonSerializer.Serialize(await ListedAsync(client, year, proposal), Json);

        (Guid Proposal, Guid Change, object Body, HttpStatusCode Status, string Code)[] refusals =
        [
            (missing, dated, new { month = 8 }, HttpStatusCode.NotFound, "Budget.ProposalNotFound"),
            (proposal, missing, new { month = 8 }, HttpStatusCode.NotFound, "Budget.ProposalChangeNotFound"),
            (proposal, dated, new { }, HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (proposal, dated, new { percent = 5m }, HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (proposal, dated, new { month = 9 }, HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (proposal, dated, new { month = 13 }, HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (proposal, dated, new { line = new { name = "No" } }, HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (proposal, single, new { month = 4 }, HttpStatusCode.UnprocessableEntity, "Budget.OverrideMonthFrozen"),
            (proposal, line, new { name = "Outside its line" }, HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (proposal, line, new { line = new { beneficiary = new { household = false } } }, HttpStatusCode.BadRequest, "Budget.InvalidBeneficiary"),
            (proposal, line, new { line = new { payers = new[] { new PayerDto(missing, 100) } } }, HttpStatusCode.UnprocessableEntity, "Budget.PayerNotAMember"),
            (proposal, line, new { line = new { lineType = "event" } }, HttpStatusCode.UnprocessableEntity, "Budget.EventLineCannotFollow"),
            (proposal, follow, new { percentage = new { rate = 5m } }, HttpStatusCode.BadRequest, "Budget.InvalidPercentage"),
            (proposal, removal, new { month = 10 }, HttpStatusCode.BadRequest, "Budget.InvalidProposalChange")
        ];

        noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        foreach ((Guid proposalId, Guid changeId, object body, HttpStatusCode status, string code) in refusals)
        {
            HttpResponseMessage refused = await EditAsync(client, year, proposalId, changeId, body);
            string text = await refused.Content.ReadAsStringAsync(Cancellation);
            refused.StatusCode.ShouldBe(status, $"{JsonSerializer.Serialize(body)}: {text}");
            text.ShouldContain($"\"{code}\"");
        }

        JsonSerializer.Serialize(await ListedAsync(client, year, proposal), Json).ShouldBe(before);
    }

    [Test]
    public async Task ATakenOutChangeLeavesTheListAndTheRestStays()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto keep = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        ProposalChangeDto dismiss = await StagedAsync(client, year, s.Proposal.Id, EventAmount(s.Service.Id, 9, 2400m));
        PlanDto planBefore = await GetPlanAsync(client, year);

        HttpResponseMessage response = await client.DeleteAsync(ChangeUrl(year, s.Proposal.Id, dismiss.Id), Cancellation);
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto planAfter = await GetPlanAsync(client, year);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(keep.Id);
        listed.Name.ShouldBe("Move to the new school");
        planAfter.ShouldBe(planBefore, new PlanComparer());
    }

    [Test]
    public async Task TakingANewLineOutAlsoTakesOutTheChangesStagedToIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto gym = await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "Gym"));
        await StagedAsync(client, year, s.Proposal.Id, Dated(gym.LineId!.Value, 6, 450m));
        ProposalChangeDto water = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        HttpResponseMessage response = await client.DeleteAsync(ChangeUrl(year, s.Proposal.Id, gym.Id), Cancellation);
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(water.Id);
    }

    [Test]
    public async Task ANewTriggerIsStagedAndAChangeFollowsItUntilItIsTakenOut()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        PlanDto before = await GetPlanAsync(client, year);

        ProposalChangeDto job = await StagedAsync(client, year, s.Proposal.Id, NewTrigger(" New job ", 7));
        ProposalChangeDto follows = await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, job.TriggerId, amount: 100m));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        IReadOnlyList<decimal> water = (await PreviewedLinesAsync(client, year, s.Proposal.Id)).Single(l => l.Id == s.Water.Id).Months;
        PlanDto after = await GetPlanAsync(client, year);
        HttpResponseMessage takenOut = await client.DeleteAsync(ChangeUrl(year, s.Proposal.Id, job.Id), Cancellation);

        (job.Kind, job.Name, job.Month, job.TriggerId, job.LineId).ShouldBe((ProposalChangeKind.NewTrigger, "New job", 7, job.Id, null));
        follows.TriggerId.ShouldBe(job.TriggerId);
        listed.Changes.ShouldNotBeNull().Select(c => (c.Kind, c.Name, c.Month, c.TriggerId)).ShouldBe(
            [(ProposalChangeKind.NewTrigger, "New job", 7, job.Id), (ProposalChangeKind.ConditionalChange, null, null, job.Id)]);
        water.ShouldBe([0m, 0m, 0m, 0m, 500m, 500m, 600m, 600m, 600m, 600m, 600m, 600m]);
        after.ShouldBe(before, new PlanComparer());
        (await TriggersAsync(client, year)).ShouldBe([s.School]);
        takenOut.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await StoredChangeCountAsync(factory, year)).ShouldBe(0);
    }

    [Test]
    public async Task AMovedTriggerPreviewsInThePlanTheHouseholdsViewAndTheMonthTableAndCommitsAsPreviewed()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines/{s.Water.Id}/conditional-changes",
            new ConditionalChangeRequest(s.School.Id, null, 100m),
            Cancellation)).EnsureSuccessStatusCode();

        ProposalChangeDto renamed = await StagedAsync(client, year, s.Proposal.Id, ChangeTrigger(s.School.Id, name: "Big school"));
        ProposalChangeDto moved = await StagedAsync(client, year, s.Proposal.Id, ChangeTrigger(s.School.Id, month: 10));
        ProposalChangeDto only = (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldNotBeNull().ShouldHaveSingleItem();
        IReadOnlyList<decimal> water = (await PreviewedLinesAsync(client, year, s.Proposal.Id)).Single(l => l.Id == s.Water.Id).Months;
        (ViewLineDto Household, MonthLineDto Month) shown = await ViewedAsync(factory, year, 9, s.Water.Id, s.Proposal.Id);
        TriggerDto stored = (await TriggersAsync(client, year)).Single();
        HttpResponseMessage committed = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);
        PlanDto plan = await GetPlanAsync(client, year);

        (renamed.Name, renamed.Month).ShouldBe(("Big school", null));
        (moved.Kind, moved.Name, moved.Month, moved.TriggerId).ShouldBe((ProposalChangeKind.TriggerChange, null, 10, s.School.Id));
        only.ShouldBeEquivalentTo(moved);
        decimal[] expected = [0m, 0m, 0m, 0m, 500m, 500m, 500m, 500m, 500m, 600m, 600m, 600m];
        water.ShouldBe(expected);
        shown.Household.Planned.ShouldBe(expected);
        shown.Month.Planned.ShouldBe(500m);
        stored.ShouldBe(s.School);
        committed.StatusCode.ShouldBe(HttpStatusCode.OK, await committed.Content.ReadAsStringAsync(Cancellation));
        plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id).Months.ShouldBe(expected);
        (await TriggersAsync(client, year)).ShouldBe([s.School with { ExpectedMonth = 10 }]);
    }

    [Test]
    [Arguments(ProposalChangeKind.Override)]
    [Arguments(ProposalChangeKind.EventAmount)]
    [Arguments(ProposalChangeKind.YearlyChange)]
    [Arguments(ProposalChangeKind.SeasonalVariation)]
    [Arguments(ProposalChangeKind.ConditionalChange)]
    [Arguments(ProposalChangeKind.TriggeredPayers)]
    [Arguments(ProposalChangeKind.TriggeredRentalShare)]
    public async Task ARemovalIsStoredPreviewedAndCommittedAndTheStoredPlanKeepsTheChangeUntilThen(ProposalChangeKind kind)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        Guid lineId = kind == ProposalChangeKind.EventAmount ? s.Service.Id : s.Water.Id;
        IReadOnlyList<decimal> without = (await GetPlanAsync(client, year)).Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId).Months;
        RemovedChangeDto removes = await AddPlanChangeAsync(client, year, s, kind);
        PlanDto before = await GetPlanAsync(client, year);

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, Removal(lineId, removes));
        string body = await response.Content.ReadAsStringAsync(Cancellation);
        ProposalChangeDto staged = (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
        ProposalChangeDto listed = (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldNotBeNull().ShouldHaveSingleItem();
        PlanLineDto previewed = (await PreviewedLinesAsync(client, year, s.Proposal.Id)).Single(l => l.Id == lineId);
        PlanDto after = await GetPlanAsync(client, year);
        HttpResponseMessage committed = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, body);
        (staged.Kind, staged.LineId, staged.Month, staged.Removes).ShouldBe((ProposalChangeKind.Removal, lineId, null, removes));
        body.ShouldContain("\"kind\":\"removal\"");
        body.ShouldContain(removes.Id is { } id ? $"\"id\":\"{id}\"}}" : $"\"month\":{removes.Month}}}");
        listed.ShouldBe(staged);
        previewed.Months.ShouldBe(without);
        ((previewed.YearlyChanges?.Count, previewed.SeasonalVariations?.Count, previewed.ConditionalChanges?.Count)).ShouldBe((0, 0, 0));
        ((previewed.TriggeredPayers?.Count, previewed.TriggeredRentalShares?.Count)).ShouldBe((0, 0));
        after.ShouldBe(before, new PlanComparer());
        committed.StatusCode.ShouldBe(HttpStatusCode.OK, await committed.Content.ReadAsStringAsync(Cancellation));
        (await GetPlanAsync(client, year)).Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId).Months.ShouldBe(without);
    }

    [Test]
    public async Task ARemovalOfWhatThePlanDoesntHaveIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        Guid water = s.Water.Id;
        Guid stranger = Guid.NewGuid();

        (StageProposalChangeRequest Request, HttpStatusCode Status, string Code)[] refusals =
        [
            (Removal(null, new(ProposalChangeKind.Override, 9)), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Removal(water, null), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Removal(water, new(null, 9)), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Removal(water, new(ProposalChangeKind.PayersChange, 9)), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Removal(water, new(ProposalChangeKind.Override, 13)), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (Removal(water, new(ProposalChangeKind.Override, 4)), HttpStatusCode.UnprocessableEntity, "Budget.OverrideMonthFrozen"),
            (Removal(water, new(ProposalChangeKind.Override, 9)), HttpStatusCode.NotFound, "Budget.OverrideNotFound"),
            (Removal(water, new(ProposalChangeKind.EventAmount, 9)), HttpStatusCode.UnprocessableEntity, "Budget.NotAnEventLine"),
            (Removal(s.Service.Id, new(ProposalChangeKind.EventAmount, 4)), HttpStatusCode.UnprocessableEntity, "Budget.EventAmountMonthFrozen"),
            (Removal(s.Service.Id, new(ProposalChangeKind.EventAmount, 12)), HttpStatusCode.NotFound, "Budget.EventAmountNotFound"),
            (Removal(water, new(ProposalChangeKind.YearlyChange, Id: stranger)), HttpStatusCode.NotFound, "Budget.YearlyChangeNotFound"),
            (Removal(water, new(ProposalChangeKind.SeasonalVariation, Id: stranger)), HttpStatusCode.NotFound, "Budget.SeasonalVariationNotFound"),
            (Removal(water, new(ProposalChangeKind.ConditionalChange, Id: stranger)), HttpStatusCode.NotFound, "Budget.ConditionalChangeNotFound"),
            (Removal(water, new(ProposalChangeKind.TriggeredPayers, Id: stranger)), HttpStatusCode.NotFound, "Budget.TriggerEffectNotFound"),
            (Removal(water, new(ProposalChangeKind.TriggeredRentalShare, Id: stranger)), HttpStatusCode.NotFound, "Budget.TriggerEffectNotFound"),
            (Removal(stranger, new(ProposalChangeKind.Override, 9)), HttpStatusCode.NotFound, "Budget.LineNotFound")
        ];

        foreach ((StageProposalChangeRequest request, HttpStatusCode status, string code) in refusals)
        {
            HttpResponseMessage refused = await StageAsync(client, year, s.Proposal.Id, request);
            string body = await refused.Content.ReadAsStringAsync(Cancellation);
            refused.StatusCode.ShouldBe(status, body);
            body.ShouldContain($"\"{code}\"");
        }

        (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldBeEmpty();
    }

    [Test]
    public async Task TwoProposalsThatChangeTheSameTriggerClashAndTheConflictNamesIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalDto other = await CreatedAsync(client, year, "Wait a year");
        await StagedAsync(client, year, s.Proposal.Id, ChangeTrigger(s.School.Id, month: 10));
        await StagedAsync(client, year, other.Id, ChangeTrigger(s.School.Id, month: 12));

        PlanDto preview = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={s.Proposal.Id},{other.Id}", Json, Cancellation)).ShouldNotBeNull();
        ProposalConflictDto conflict = preview.Proposals.ShouldNotBeNull()[1].Conflict.ShouldNotBeNull();

        (conflict.ProposalId, conflict.TriggerId, conflict.TriggerName).ShouldBe((s.Proposal.Id, s.School.Id, "New school"));
        (conflict.LineId, conflict.LineName).ShouldBe((null, null));
        conflict.Months.ShouldBeEmpty();
    }

    [Test]
    public async Task ADismissedProposalTakesItsStoredChangesWithIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "Gym"));
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        HttpResponseMessage dismissed = await client.DeleteAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}", Cancellation);
        int stored = await StoredChangeCountAsync(factory, year);

        dismissed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        stored.ShouldBe(0);
    }

    [Test]
    public async Task ARefusedChangeIsNeverStagedOrShown()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        Guid stranger = Guid.NewGuid();
        RentalUnitDto unit = await AddRentalUnitAsync(client);

        (StageProposalChangeRequest Request, HttpStatusCode Status, string Code)[] refusals =
        [
            (new StageProposalChangeRequest(null), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (new StageProposalChangeRequest((ProposalChangeKind)99), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (NewTrigger("New job", null), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (NewTrigger(" ", 7), HttpStatusCode.BadRequest, "Budget.InvalidTriggerName"),
            (NewTrigger("New job", 13), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (NewTrigger("New job", 4), HttpStatusCode.UnprocessableEntity, "Budget.TriggerMonthFrozen"),
            (ChangeTrigger(null, month: 10), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (ChangeTrigger(s.School.Id), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (ChangeTrigger(stranger, month: 10), HttpStatusCode.NotFound, "Budget.TriggerNotFound"),
            (ChangeTrigger(s.School.Id, month: 4), HttpStatusCode.UnprocessableEntity, "Budget.TriggerMonthFrozen"),
            (ChangeTrigger(s.School.Id, name: new string('x', 91)), HttpStatusCode.BadRequest, "Budget.InvalidTriggerName"),
            (Dated(null, 6, 900m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Dated(s.Water.Id, null, 900m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Dated(s.Water.Id, 6, null), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Dated(s.Water.Id, 0, 900m), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (Dated(s.Water.Id, 13, 900m), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (Dated(s.Water.Id, 6, -1m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Dated(s.Service.Id, 6, 900m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Dated(stranger, 6, 900m), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (EventAmount(s.Service.Id, 4, 2400m), HttpStatusCode.UnprocessableEntity, "Budget.EventAmountMonthFrozen"),
            (EventAmount(s.Service.Id, 13, 2400m), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (EventAmount(s.Service.Id, 9, -5m), HttpStatusCode.BadRequest, "Budget.InvalidEventAmount"),
            (EventAmount(s.Water.Id, 9, 2400m), HttpStatusCode.UnprocessableEntity, "Budget.NotAnEventLine"),
            (EventAmount(stranger, 9, 2400m), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (Override(null, 9, 100m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Override(s.Water.Id, null, 100m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Override(s.Water.Id, 9, null), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Override(s.Water.Id, 4, 100m), HttpStatusCode.UnprocessableEntity, "Budget.OverrideMonthFrozen"),
            (Override(s.Water.Id, 13, 100m), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (Override(s.Water.Id, 9, -5m), HttpStatusCode.BadRequest, "Budget.InvalidOverride"),
            (Override(stranger, 9, 100m), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (Yearly(null, 9, percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Yearly(s.Water.Id, null, percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Yearly(s.Water.Id, 13, percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (Yearly(s.Water.Id, 4, percent: 10m), HttpStatusCode.UnprocessableEntity, "Budget.YearlyChangeMonthFrozen"),
            (Yearly(s.Water.Id, 9), HttpStatusCode.BadRequest, "Budget.InvalidYearlyChange"),
            (Yearly(s.Water.Id, 9, percent: 10m, amount: 50m), HttpStatusCode.BadRequest, "Budget.InvalidYearlyChange"),
            (Yearly(stranger, 9, percent: 10m), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (Seasonal(null, [9], percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Seasonal(s.Water.Id, null, percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidSeasonalVariation"),
            (Seasonal(s.Water.Id, [9, 9], percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidSeasonalVariation"),
            (Seasonal(s.Water.Id, [0], percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (Seasonal(s.Water.Id, [1, 4], percent: 10m), HttpStatusCode.UnprocessableEntity, "Budget.SeasonalVariationMonthsFrozen"),
            (Seasonal(s.Service.Id, [9], percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidSeasonalVariation"),
            (Seasonal(stranger, [9], percent: 10m), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (Conditional(s.Water.Id, s.School.Id), HttpStatusCode.BadRequest, "Budget.InvalidConditionalChange"),
            (Conditional(s.Water.Id, s.School.Id, percent: 10m, amount: 50m), HttpStatusCode.BadRequest, "Budget.InvalidConditionalChange"),
            (Conditional(s.Water.Id, s.School.Id, percent: -101m), HttpStatusCode.BadRequest, "Budget.InvalidConditionalChange"),
            (Conditional(s.Water.Id, stranger, percent: 10m), HttpStatusCode.NotFound, "Budget.TriggerNotFound"),
            (Conditional(stranger, s.School.Id, percent: 10m), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (Conditional(s.Water.Id, null, percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Conditional(null, s.School.Id, percent: 10m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (new StageProposalChangeRequest(ProposalChangeKind.NewLine), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (NewLine(s, "   "), HttpStatusCode.BadRequest, "Budget.InvalidLineName"),
            (NewLine(s, "Gym", categoryId: stranger), HttpStatusCode.UnprocessableEntity, "Budget.CategoryNotFound"),
            (NewLine(s, "Gym", payer: stranger), HttpStatusCode.UnprocessableEntity, "Budget.PayerNotAMember"),
            (NewLine(s, "Gym", share: 60), HttpStatusCode.BadRequest, "Budget.InvalidPayers"),
            (NewLine(s, "Gym", withBeneficiary: false), HttpStatusCode.BadRequest, "Budget.InvalidBeneficiary"),
            (NewLine(s, "Gym", payslip: true), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (NewLine(s, "Gym", rentalUnit: true), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (RentalShare(null, unit.Id, 6, 30m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (RentalShare(s.Water.Id, null, 6, 30m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (RentalShare(s.Water.Id, unit.Id, null, 30m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (RentalShare(s.Water.Id, unit.Id, 6, null), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (RentalShare(s.Water.Id, unit.Id, 13, 30m), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (RentalShare(s.Water.Id, unit.Id, 6, 101m), HttpStatusCode.BadRequest, "Budget.InvalidRentalShare"),
            (RentalShare(stranger, unit.Id, 6, 30m), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (RentalShare(s.Water.Id, stranger, 6, 30m), HttpStatusCode.UnprocessableEntity, "RentalUnit.NotFound")
        ];

        List<string> problems = [];
        foreach ((StageProposalChangeRequest request, HttpStatusCode status, string code) in refusals)
        {
            HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, request);
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            string actual = $"{(int)response.StatusCode} {body.RootElement.GetProperty("code").GetString()}";
            if (actual != $"{(int)status} {code}")
            {
                problems.Add($"{request.Kind} {request}: expected {(int)status} {code}, got {actual}");
            }
        }

        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        int stored = await StoredChangeCountAsync(factory, year);

        problems.ShouldBeEmpty();
        listed.Changes.ShouldNotBeNull().ShouldBeEmpty();
        stored.ShouldBe(0);
    }

    [Test]
    public async Task AWhoPaysChangeIsStoredWithItsPayersShownInTheProposalAndThePlanStays()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        User other = await OtherMemberAsync(factory);
        PlanDto planBefore = await GetPlanAsync(client, year);
        PayerDto[] payers = [new(s.Member.Id.Value, 60), new(other.Id.Value, 40)];

        ProposalChangeDto staged = await StagedAsync(client, year, s.Proposal.Id, WhoPays(s.Water.Id, 6, payers));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto planAfter = await GetPlanAsync(client, year);
        Line stored = await StoredLineAsync(factory, year, s.Water.Id);

        staged.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.PayersChange),
            c => c.LineId.ShouldBe(s.Water.Id),
            c => c.Month.ShouldBe(6),
            c => c.Amount.ShouldBeNull(),
            c => c.Payers.ShouldNotBeNull().OrderBy(p => p.Percent).ShouldBe(payers.OrderBy(p => p.Percent)));
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Payers.ShouldNotBeNull().Count.ShouldBe(2);
        planAfter.ShouldBe(planBefore, new PlanComparer());
        stored.PayerChanges.ShouldBeEmpty();
    }

    [Test]
    public async Task AWhoPaysChangeIsPreviewedAndCommittedFromItsMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        User other = await OtherMemberAsync(factory);
        await StagedAsync(client, year, s.Proposal.Id, WhoPays(s.Water.Id, 7, [new PayerDto(other.Id.Value, 100)]));

        PlanDto preview = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={s.Proposal.Id}", Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage commit = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);
        Line committed = await StoredLineAsync(factory, year, s.Water.Id);

        IReadOnlyList<PlanPayersDto> previewed = preview.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id)
            .Payers.ShouldNotBeNull();
        previewed.Where(p => p.Month < 7).ShouldAllBe(p => !p.Proposed && p.Payers.Single().UserId == s.Member.Id.Value);
        previewed.Where(p => p.Month >= 7).ShouldAllBe(p => p.Proposed && p.Payers.Single().UserId == other.Id.Value);
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        committed.PayersFor(6, new Dictionary<TriggerId, int>()).ShouldBe([new Menlo.Lib.Budget.ValueObjects.Payer(s.Member.Id, 100)]);
        committed.PayersFor(7, new Dictionary<TriggerId, int>()).ShouldBe([new Menlo.Lib.Budget.ValueObjects.Payer(other.Id, 100)]);
        committed.PlannedAmounts.Where(p => p.Month >= 5).ShouldAllBe(p => p.Amount.Amount == 500m);
    }

    [Test]
    public async Task AnOverrideIsStagedPreviewedAndCommittedInItsMonthAlone()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        PlanDto planBefore = await GetPlanAsync(client, year);

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, Override(s.Water.Id, 9, 900m));
        ProposalChangeDto staged = (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto planAfter = await GetPlanAsync(client, year);
        PlanDto preview = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={s.Proposal.Id}", Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage commit = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);
        Line committed = await StoredLineAsync(factory, year, s.Water.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        staged.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.Override),
            c => c.LineId.ShouldBe(s.Water.Id),
            c => c.Month.ShouldBe(9),
            c => c.Amount.ShouldBe(900m));
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(staged);
        planAfter.ShouldBe(planBefore, new PlanComparer());
        PlanLineDto water = preview.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id);
        water.Months.ShouldBe([0m, 0m, 0m, 0m, 500m, 500m, 500m, 500m, 900m, 500m, 500m, 500m]);
        water.MonthLayers.ShouldNotBeNull()[8].CalculatedAmount.ShouldBe(500m);
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        committed.Overrides.ShouldHaveSingleItem().ShouldSatisfyAllConditions(o => o.Month.ShouldBe(9), o => o.Amount.Amount.ShouldBe(900m));
        committed.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)
            .ShouldBe(water.Months.Skip(12 - committed.PlannedAmounts.Count));
    }

    [Test]
    public async Task AYearlyChangeAndASeasonalVariationAreStagedPreviewedAndCommitted()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        PlanDto planBefore = await GetPlanAsync(client, year);

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, Yearly(s.Water.Id, 9, percent: 10m));
        ProposalChangeDto yearly = (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
        ProposalChangeDto seasonal = await StagedAsync(client, year, s.Proposal.Id, Seasonal(s.Water.Id, [12, 2, 6], amount: 40m));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto planAfter = await GetPlanAsync(client, year);
        PlanDto preview = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={s.Proposal.Id}", Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage commit = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);
        Line committed = await StoredLineAsync(factory, year, s.Water.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        yearly.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.YearlyChange),
            c => c.Month.ShouldBe(9),
            c => c.Percent.ShouldBe(10m),
            c => c.Amount.ShouldBeNull(),
            c => c.Months.ShouldBeNull());
        listed.Changes.ShouldNotBeNull().Count.ShouldBe(2);
        listed.Changes[0].ShouldBe(yearly);
        listed.Changes[1].ShouldSatisfyAllConditions(
            c => c.Id.ShouldBe(seasonal.Id),
            c => c.Kind.ShouldBe(ProposalChangeKind.SeasonalVariation),
            c => c.Months.ShouldBe([2, 6, 12]),
            c => c.Amount.ShouldBe(40m));
        planAfter.ShouldBe(planBefore, new PlanComparer());
        PlanLineDto water = preview.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id);
        water.Months.ShouldBe([0m, 0m, 0m, 0m, 500m, 540m, 500m, 500m, 550m, 550m, 550m, 590m]);
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        committed.YearlyChanges.ShouldHaveSingleItem().FromMonth.ShouldBe(9);
        committed.SeasonalVariations.ShouldHaveSingleItem().Months.ShouldBe([2, 6, 12]);
        committed.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)
            .ShouldBe(water.Months.Skip(12 - committed.PlannedAmounts.Count));
    }

    [Test]
    public async Task WhoPaysAndARentalShareThatFollowATriggerAreStoredPreviewedAndCommitted()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        User partner = await OtherMemberAsync(factory);
        RentalUnitDto unit = await AddRentalUnitAsync(client);
        PlanDto before = await GetPlanAsync(client, year);
        PayerDto[] split = [new(s.Member.Id.Value, 60), new(partner.Id.Value, 40)];

        ProposalChangeDto job = await StagedAsync(client, year, s.Proposal.Id, NewTrigger("New job", 7));
        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, PaysOnce(s.Water.Id, job.TriggerId, split));
        string body = await response.Content.ReadAsStringAsync(Cancellation);
        ProposalChangeDto payers = (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
        ProposalChangeDto share = await StagedAsync(client, year, s.Proposal.Id, ShareOnce(s.Water.Id, s.School.Id, unit.Id, 40m));
        IReadOnlyList<ProposalChangeDto> listed = (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldNotBeNull();
        PlanDto after = await GetPlanAsync(client, year);
        PlanLineDto previewed = (await PreviewedLinesAsync(client, year, s.Proposal.Id)).Single(l => l.Id == s.Water.Id);
        HttpResponseMessage committed = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);
        PlanLineDto line = (await GetPlanAsync(client, year)).Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id);
        TriggerDto added = (await TriggersAsync(client, year)).Single(t => t.Name == "New job");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, body);
        body.ShouldContain("\"kind\":\"triggeredPayers\"");
        (payers.LineId, payers.TriggerId, payers.Month).ShouldBe((s.Water.Id, job.TriggerId, null));
        payers.Payers.ShouldNotBeNull().ShouldBe(split, ignoreOrder: true);
        (share.Kind, share.LineId, share.TriggerId, share.RentalUnitId, share.Percent)
            .ShouldBe((ProposalChangeKind.TriggeredRentalShare, s.Water.Id, s.School.Id, unit.Id, 40m));
        listed.Select(c => c.Id).ShouldBe([job.Id, payers.Id, share.Id]);
        listed[1].Payers.ShouldNotBeNull().ShouldBe(split, ignoreOrder: true);
        after.ShouldBe(before, new PlanComparer());
        previewed.TriggeredPayers.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(payers.Id);
        previewed.TriggeredRentalShares.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(share.Id);
        previewed.Payers.ShouldNotBeNull().Select(p => (p.Payers.Count, p.Proposed))
            .ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= 7 ? (2, true) : (1, false))]);
        previewed.RentalShares.ShouldNotBeNull().Select(m => m.Shares.SingleOrDefault()?.Percent ?? 0m)
            .ShouldBe([.. Enumerable.Range(1, 12).Select(m => m >= s.School.ExpectedMonth ? 40m : 0m)]);
        committed.StatusCode.ShouldBe(HttpStatusCode.OK, await committed.Content.ReadAsStringAsync(Cancellation));
        TriggeredPayersDto paysOnce = line.TriggeredPayers.ShouldNotBeNull().ShouldHaveSingleItem();
        paysOnce.TriggerId.ShouldBe(added.Id);
        paysOnce.Payers.ShouldBe(split, ignoreOrder: true);
        TriggeredRentalShareDto shareOnce = line.TriggeredRentalShares.ShouldNotBeNull().ShouldHaveSingleItem();
        (shareOnce.TriggerId, shareOnce.RentalUnitId, shareOnce.Percent).ShouldBe((s.School.Id, unit.Id, 40m));
    }

    [Test]
    public async Task ARefusedChangeThatFollowsATriggerIsNeverStaged()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        RentalUnitDto unit = await AddRentalUnitAsync(client);
        (Guid water, Guid school, Guid stranger) = (s.Water.Id, s.School.Id, Guid.NewGuid());
        PayerDto[] all = [new(s.Member.Id.Value, 100)];

        (StageProposalChangeRequest Request, HttpStatusCode Status, string Code)[] refusals =
        [
            (PaysOnce(null, school, all), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (PaysOnce(water, null, all), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (PaysOnce(water, school, null), HttpStatusCode.BadRequest, "Budget.InvalidPayers"),
            (PaysOnce(water, school, [new(s.Member.Id.Value, 90)]), HttpStatusCode.BadRequest, "Budget.InvalidPayers"),
            (PaysOnce(water, school, [new(stranger, 100)]), HttpStatusCode.UnprocessableEntity, "Budget.PayerNotAMember"),
            (PaysOnce(water, stranger, all), HttpStatusCode.NotFound, "Budget.TriggerNotFound"),
            (PaysOnce(stranger, school, all), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (ShareOnce(null, school, unit.Id, 40m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (ShareOnce(water, null, unit.Id, 40m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (ShareOnce(water, school, null, 40m), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (ShareOnce(water, school, unit.Id, null), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (ShareOnce(water, school, unit.Id, 101m), HttpStatusCode.BadRequest, "Budget.InvalidRentalShare"),
            (ShareOnce(water, school, stranger, 40m), HttpStatusCode.UnprocessableEntity, "RentalUnit.NotFound"),
            (ShareOnce(water, stranger, unit.Id, 40m), HttpStatusCode.NotFound, "Budget.TriggerNotFound"),
            (ShareOnce(stranger, school, unit.Id, 40m), HttpStatusCode.NotFound, "Budget.LineNotFound")
        ];

        foreach ((StageProposalChangeRequest request, HttpStatusCode status, string code) in refusals)
        {
            HttpResponseMessage refused = await StageAsync(client, year, s.Proposal.Id, request);
            string body = await refused.Content.ReadAsStringAsync(Cancellation);
            refused.StatusCode.ShouldBe(status, body);
            body.ShouldContain($"\"{code}\"");
        }

        (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldBeEmpty();
    }

    [Test]
    public async Task ARentalShareIsStagedPreviewedAndCommittedAndTheUnitsProfitMoves()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        RentalUnitDto unit = await AddRentalUnitAsync(client);
        PlanDto planBefore = await GetPlanAsync(client, year);

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, RentalShare(s.Water.Id, unit.Id, 7, 30m));
        ProposalChangeDto staged = (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto planAfter = await GetPlanAsync(client, year);
        PlanDto preview = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={s.Proposal.Id}", Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage commit = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);
        Line committed = await StoredLineAsync(factory, year, s.Water.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        staged.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.RentalShareChange),
            c => c.LineId.ShouldBe(s.Water.Id),
            c => c.RentalUnitId.ShouldBe(unit.Id),
            c => c.Month.ShouldBe(7),
            c => c.Percent.ShouldBe(30m));
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(staged);
        planAfter.ShouldBe(planBefore, new PlanComparer());
        PlanLineDto water = preview.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id);
        water.Months.ShouldBe(planBefore.Categories.SelectMany(c => c.Lines).Single(l => l.Id == s.Water.Id).Months);
        IReadOnlyList<PlanRentalSharesDto> shares = water.RentalShares.ShouldNotBeNull();
        shares.Where(m => m.Month < 7).ShouldAllBe(m => m.Shares.Count == 0);
        shares.Where(m => m.Month >= 7).ShouldAllBe(m => m.Shares.Single() == new RentalUnitShareDto(unit.Id, 30m));
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        committed.RentalShares.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            r => r.RentalUnitId.Value.ShouldBe(unit.Id),
            r => r.FromMonth.ShouldBe(7),
            r => r.Percent.ShouldBe(30m));
    }

    [Test]
    public async Task APercentageIsStagedPreviewedAndCommittedAndItsFollowerMovesWithIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        LineDto tithe = await AddLineAsync(client, year, s.Home.Id, s.Member, "Tithe", LineType.Fixed);
        LineDto gift = await AddLineAsync(client, year, s.Home.Id, s.Member, "Gift", LineType.Fixed);
        await FollowAsync(client, year, gift.Id, new PercentageValue(50m, tithe.Id));
        PlanDto planBefore = await GetPlanAsync(client, year);

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, Follow(tithe.Id, 12.5m, s.Water.Id));
        ProposalChangeDto staged = (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation)).ShouldNotBeNull();
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanDto planAfter = await GetPlanAsync(client, year);
        PlanLineDto[] preview = await PreviewedLinesAsync(client, year, s.Proposal.Id);
        HttpResponseMessage commit = await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation);
        PlanLineDto[] committed = [.. (await GetPlanAsync(client, year)).Categories.SelectMany(c => c.Lines)];

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        staged.Kind.ShouldBe(ProposalChangeKind.PercentageChange);
        staged.Percentage.ShouldBe(new PercentageDto(12.5m, s.Water.Id, null, "Water"));
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(staged);
        planAfter.ShouldBe(planBefore, new PlanComparer());
        PlanLineDto previewed = preview.Single(l => l.Id == tithe.Id);
        previewed.Percentage.ShouldBe(new PercentageDto(12.5m, s.Water.Id, null, "Water"));
        previewed.Months.ShouldBe([0m, 0m, 0m, 0m, 62.5m, 62.5m, 62.5m, 62.5m, 62.5m, 62.5m, 62.5m, 62.5m]);
        preview.Single(l => l.Id == gift.Id).Months[4].ShouldBe(31.25m);
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        committed.Single(l => l.Id == tithe.Id).ShouldSatisfyAllConditions(
            l => l.Percentage.ShouldBe(previewed.Percentage),
            l => l.Months.ShouldBe(previewed.Months));
        committed.Single(l => l.Id == gift.Id).Months[4].ShouldBe(31.25m);
    }

    [Test]
    public async Task ANullPercentageStagesALineBackToTypedAmounts()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        LineDto tithe = await AddLineAsync(client, year, s.Home.Id, s.Member, "Tithe", LineType.Fixed);
        await FollowAsync(client, year, tithe.Id, new PercentageValue(10m, s.Water.Id));

        HttpResponseMessage response = await client.PostAsync(
            $"/api/budgets/{year}/proposals/{s.Proposal.Id}/changes",
            new StringContent($$"""{"kind":"percentageChange","lineId":"{{tithe.Id}}","percentage":null}""", System.Text.Encoding.UTF8, "application/json"),
            Cancellation);
        await StagedAsync(client, year, s.Proposal.Id, Dated(tithe.Id, 8, 75m));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);
        PlanLineDto previewed = (await PreviewedLinesAsync(client, year, s.Proposal.Id)).Single(l => l.Id == tithe.Id);
        (await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation)).EnsureSuccessStatusCode();
        PlanLineDto committed = (await GetPlanAsync(client, year)).Categories.SelectMany(c => c.Lines).Single(l => l.Id == tithe.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        listed.Changes.ShouldNotBeNull()[0].ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.PercentageChange),
            c => c.Percentage.ShouldBeNull());
        previewed.Percentage.ShouldBeNull();
        previewed.Months.Skip(4).ShouldBe([50m, 50m, 50m, 75m, 75m, 75m, 75m, 75m]);
        committed.Percentage.ShouldBeNull();
        committed.Months.ShouldBe(previewed.Months);
    }

    [Test]
    public async Task ARefusedPercentageIsNeverStagedOrShown()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        LineDto tithe = await AddLineAsync(client, year, s.Home.Id, s.Member, "Tithe", LineType.Fixed);
        await FollowAsync(client, year, tithe.Id, new PercentageValue(10m, s.Water.Id));
        PayslipDto payslip = await AddPayslipAsync(client, year, s.Member);

        (StageProposalChangeRequest Request, HttpStatusCode Status, string Code)[] refusals =
        [
            (new(ProposalChangeKind.PercentageChange, tithe.Id), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Follow(null, 10m, s.Water.Id), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (Follow(tithe.Id, 101m, s.Water.Id), HttpStatusCode.BadRequest, "Budget.InvalidPercentage"),
            (Follow(tithe.Id, 10m, null), HttpStatusCode.BadRequest, "Budget.InvalidPercentage"),
            (Follow(Guid.NewGuid(), 10m, s.Water.Id), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (Follow(tithe.Id, 10m, Guid.NewGuid()), HttpStatusCode.NotFound, "Budget.LineNotFound"),
            (new(ProposalChangeKind.PercentageChange, tithe.Id, Percentage: new PercentageValue(10m, BasePayslipId: Guid.NewGuid())), HttpStatusCode.NotFound, "Budget.PayslipNotFound"),
            (Follow(s.Service.Id, 10m, s.Water.Id), HttpStatusCode.UnprocessableEntity, "Budget.EventLineCannotFollow"),
            (Follow(payslip.NetPay.Id, 10m, s.Water.Id), HttpStatusCode.UnprocessableEntity, "Budget.NetPayCannotFollow"),
            (Follow(s.Water.Id, 10m, tithe.Id), HttpStatusCode.UnprocessableEntity, "Budget.PercentageCycle"),
            (Dated(tithe.Id, 6, 100m), HttpStatusCode.UnprocessableEntity, "Budget.LineIsCalculated")
        ];

        List<string> problems = [];
        foreach ((StageProposalChangeRequest request, HttpStatusCode status, string code) in refusals)
        {
            HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, request);
            string text = await response.Content.ReadAsStringAsync(Cancellation);
            if (response.StatusCode != status || !text.Contains($"\"{code}\"", StringComparison.Ordinal))
            {
                problems.Add($"{request}: expected {(int)status} {code}, got {(int)response.StatusCode} {text}");
            }
        }

        problems.ShouldBeEmpty();
        (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldNotBeNull().ShouldBeEmpty();
        (await StoredChangeCountAsync(factory, year)).ShouldBe(0);
    }

    [Test]
    public async Task ThePreviewNamesTheLineTwoProposalsWouldMakeFollowItself()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        LineDto tithe = await AddLineAsync(client, year, s.Home.Id, s.Member, "Tithe", LineType.Fixed);
        ProposalDto other = await CreatedAsync(client, year, "Other");
        await StagedAsync(client, year, s.Proposal.Id, Follow(tithe.Id, 10m, s.Water.Id));
        await StagedAsync(client, year, other.Id, Follow(s.Water.Id, 10m, tithe.Id));

        PlanDto together = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={s.Proposal.Id}&proposals={other.Id}", Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation)).EnsureSuccessStatusCode();
        PlanDto alone = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={other.Id}", Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage commit = await client.PostAsync($"/api/budgets/{year}/proposals/{other.Id}/commit", null, Cancellation);

        together.Proposals.ShouldNotBeNull().Single(p => p.Id == other.Id).Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.Loop.ShouldBeTrue(),
            c => c.ProposalName.ShouldBe("Move to the new school"),
            c => c.LineName.ShouldBe("Water"));
        alone.Proposals.ShouldNotBeNull().Single().Conflict.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.Loop.ShouldBeTrue(),
            c => c.ProposalId.ShouldBeNull(),
            c => c.LineName.ShouldBe("Water"));
        commit.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await commit.Content.ReadAsStringAsync(Cancellation)).ShouldContain("Budget.PercentageCycle");
    }

    [Test]
    public async Task AWhoPaysChangeToANewLineOfTheProposalIsStagedPreviewedAndCommitted()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        User other = await OtherMemberAsync(factory);
        ProposalChangeDto gym = await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "Gym"));

        HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, WhoPays(gym.LineId, 7, [new PayerDto(other.Id.Value, 100)]));
        PlanDto preview = (await client.GetFromJsonAsync<PlanDto>(
            $"/api/budgets/{year}/plan?proposals={s.Proposal.Id}", Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/commit", null, Cancellation)).EnsureSuccessStatusCode();
        PlanLineDto added = (await GetPlanAsync(client, year)).Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Gym");
        Line committed = await StoredLineAsync(factory, year, added.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        IReadOnlyList<PlanPayersDto> previewed = preview.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Gym").Payers.ShouldNotBeNull();
        previewed[5].Payers.Single().UserId.ShouldBe(s.Member.Id.Value);
        previewed[6].Payers.Single().UserId.ShouldBe(other.Id.Value);
        committed.PayersFor(6, new Dictionary<TriggerId, int>()).Single().UserId.ShouldBe(s.Member.Id);
        committed.PayersFor(7, new Dictionary<TriggerId, int>()).Single().UserId.ShouldBe(other.Id);
    }

    [Test]
    public async Task StagingTheSameLineAndMonthAgainShowsOneWhoPaysChangeWithTheNewPayers()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        User other = await OtherMemberAsync(factory);
        ProposalChangeDto first = await StagedAsync(client, year, s.Proposal.Id, WhoPays(s.Water.Id, 6, [new PayerDto(other.Id.Value, 100)]));

        ProposalChangeDto again = await StagedAsync(client, year, s.Proposal.Id, WhoPays(s.Water.Id, 6, [new PayerDto(s.Member.Id.Value, 100)]));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);

        again.Id.ShouldBe(first.Id);
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Payers.ShouldNotBeNull().ShouldHaveSingleItem().UserId.ShouldBe(s.Member.Id.Value);
    }

    [Test]
    public async Task ARefusedWhoPaysChangeIsNeverStagedOrShown()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        PayerDto[] self = [new(s.Member.Id.Value, 100)];

        (StageProposalChangeRequest Request, HttpStatusCode Status, string Code)[] refusals =
        [
            (WhoPays(null, 6, self), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (WhoPays(s.Water.Id, null, self), HttpStatusCode.BadRequest, "Budget.InvalidProposalChange"),
            (WhoPays(s.Water.Id, 13, self), HttpStatusCode.BadRequest, "Budget.InvalidMonth"),
            (WhoPays(s.Water.Id, 6, [new PayerDto(s.Member.Id.Value, 60)]), HttpStatusCode.BadRequest, "Budget.InvalidPayers"),
            (WhoPays(s.Water.Id, 6, null), HttpStatusCode.BadRequest, "Budget.InvalidPayers"),
            (WhoPays(s.Water.Id, 6, [new PayerDto(Guid.NewGuid(), 100)]), HttpStatusCode.UnprocessableEntity, "Budget.PayerNotAMember"),
            (WhoPays(Guid.NewGuid(), 6, self), HttpStatusCode.NotFound, "Budget.LineNotFound")
        ];

        List<string> problems = [];
        foreach ((StageProposalChangeRequest request, HttpStatusCode status, string code) in refusals)
        {
            HttpResponseMessage response = await StageAsync(client, year, s.Proposal.Id, request);
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            string actual = $"{(int)response.StatusCode} {body.RootElement.GetProperty("code").GetString()}";
            if (actual != $"{(int)status} {code}")
            {
                problems.Add($"{request}: expected {(int)status} {code}, got {actual}");
            }
        }

        problems.ShouldBeEmpty();
        (await ListedAsync(client, year, s.Proposal.Id)).Changes.ShouldNotBeNull().ShouldBeEmpty();
        (await StoredChangeCountAsync(factory, year)).ShouldBe(0);
    }

    [Test]
    public async Task AnUnknownKindOrANonsenseBodyIsRefusedWith400AndStagesNothing()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        string url = $"/api/budgets/{year}/proposals/{s.Proposal.Id}/changes";

        HttpResponseMessage unknownKind = await client.PostAsync(
            url, new StringContent("""{"kind":"bogus"}""", System.Text.Encoding.UTF8, "application/json"), Cancellation);
        HttpResponseMessage notAMonth = await client.PostAsync(
            url,
            new StringContent($$"""{"kind":"datedChange","lineId":"{{s.Water.Id}}","month":"June","amount":1}""", System.Text.Encoding.UTF8, "application/json"),
            Cancellation);
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);

        unknownKind.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        notAMonth.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        listed.Changes.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Test]
    public async Task AChangeToAMissingYearProposalOrChangeAnswers404WithAProblem()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid missing = Guid.NewGuid();
        HttpResponseMessage noBudgetStage = await StageAsync(client, year, missing, Dated(missing, 6, 900m));
        HttpResponseMessage noBudgetTakeOut = await client.DeleteAsync(ChangeUrl(year, missing, missing), Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto staged = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        ProposalDto other = await CreatedAsync(client, year, "Other");

        HttpResponseMessage noProposalStage = await StageAsync(client, year, missing, Dated(s.Water.Id, 6, 900m));
        HttpResponseMessage noProposalTakeOut = await client.DeleteAsync(ChangeUrl(year, missing, staged.Id), Cancellation);
        HttpResponseMessage noChange = await client.DeleteAsync(ChangeUrl(year, s.Proposal.Id, missing), Cancellation);
        HttpResponseMessage inAnotherProposal = await client.DeleteAsync(ChangeUrl(year, other.Id, staged.Id), Cancellation);
        HttpResponseMessage malformedProposal = await client.DeleteAsync($"/api/budgets/{year}/proposals/not-a-guid/changes/{staged.Id}", Cancellation);
        HttpResponseMessage malformedChange = await client.DeleteAsync($"/api/budgets/{year}/proposals/{s.Proposal.Id}/changes/not-a-guid", Cancellation);
        HttpResponseMessage wrongYear = await client.DeleteAsync(ChangeUrl(year + 1, s.Proposal.Id, staged.Id), Cancellation);
        using JsonDocument noProposalProblem = JsonDocument.Parse(await noProposalStage.Content.ReadAsStringAsync(Cancellation));
        using JsonDocument noChangeProblem = JsonDocument.Parse(await noChange.Content.ReadAsStringAsync(Cancellation));
        using JsonDocument noBudgetProblem = JsonDocument.Parse(await noBudgetStage.Content.ReadAsStringAsync(Cancellation));
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);

        new[]
        {
            noBudgetStage, noBudgetTakeOut, noProposalStage, noProposalTakeOut, noChange, inAnotherProposal,
            malformedProposal, malformedChange, wrongYear
        }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
        noBudgetProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound");
        noProposalProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.ProposalNotFound");
        noChangeProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.ProposalChangeNotFound");
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(staged.Id);
    }

    [Test]
    public async Task ATakenOutChangeCantBeTakenOutTwice()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto staged = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        HttpResponseMessage first = await client.DeleteAsync(ChangeUrl(year, s.Proposal.Id, staged.Id), Cancellation);
        HttpResponseMessage second = await client.DeleteAsync(ChangeUrl(year, s.Proposal.Id, staged.Id), Cancellation);

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        second.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task AChangeOfAnotherYearsProposalIsNeverFoundOrShown()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year + 1), Cancellation)).EnsureSuccessStatusCode();
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        HttpResponseMessage stage = await StageAsync(client, year + 1, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        IReadOnlyList<ProposalDto> nextYear = (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year + 1}/proposals", Json, Cancellation)).ShouldNotBeNull();

        stage.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        nextYear.ShouldBeEmpty();
    }

    [Test]
    public async Task ATriggerAProposalFollowsCantBeRemovedUntilTheChangeIsTakenOut()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto staged = await StagedAsync(client, year, s.Proposal.Id, Conditional(s.Water.Id, s.School.Id, percent: 10m));

        HttpResponseMessage refused = await client.DeleteAsync($"/api/budgets/{year}/triggers/{s.School.Id}", Cancellation);
        await client.DeleteAsync(ChangeUrl(year, s.Proposal.Id, staged.Id), Cancellation);
        HttpResponseMessage allowed = await client.DeleteAsync($"/api/budgets/{year}/triggers/{s.School.Id}", Cancellation);

        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        allowed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Test]
    public async Task ARemovedLineTakesItsStagedChangesOutOfTheList()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        await StagedAsync(client, year, s.Proposal.Id, EventAmount(s.Service.Id, 9, 2400m));
        ProposalChangeDto water = await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));

        HttpResponseMessage removed = await client.DeleteAsync($"/api/budgets/{year}/lines/{s.Service.Id}", Cancellation);
        ProposalDto listed = await ListedAsync(client, year, s.Proposal.Id);

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        listed.Changes.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe(water.Id);
    }

    [Test]
    public async Task YearCopyCarriesTheChangesWithNextYearsLines()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup s = await SetUpAsync(factory, client, year);
        ProposalChangeDto gym = await StagedAsync(client, year, s.Proposal.Id, NewLine(s, "Gym"));
        await StagedAsync(client, year, s.Proposal.Id, Dated(s.Water.Id, 6, 900m));
        await StagedAsync(client, year, s.Proposal.Id, Dated(gym.LineId!.Value, 7, 450m));

        HttpResponseMessage copy = await client.PostAsync($"/api/budgets/{year}/copy", null, Cancellation);
        ProposalDto next = (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year + 1}/proposals", Json, Cancellation)).ShouldNotBeNull().ShouldHaveSingleItem();
        PlanDto nextPlan = await GetPlanAsync(client, year + 1);
        ProposalDto current = await ListedAsync(client, year, s.Proposal.Id);

        copy.IsSuccessStatusCode.ShouldBeTrue();
        Guid nextWater = nextPlan.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Water").Id;
        next.Id.ShouldNotBe(s.Proposal.Id);
        next.Changes.ShouldNotBeNull().Count.ShouldBe(3);
        ProposalChangeDto nextGym = next.Changes.Single(c => c.Kind == ProposalChangeKind.NewLine);
        nextGym.Id.ShouldNotBe(gym.Id);
        next.Changes.Single(c => c.Kind == ProposalChangeKind.DatedChange && c.Month == 6).LineId.ShouldBe(nextWater);
        next.Changes.Single(c => c.Kind == ProposalChangeKind.DatedChange && c.Month == 7).LineId.ShouldBe(nextGym.Id);
        nextPlan.Categories.SelectMany(c => c.Lines).ShouldNotContain(l => l.Name == "Gym");
        current.Changes.ShouldNotBeNull().Select(c => c.Id).ShouldContain(gym.Id);
    }

    [Test]
    public async Task TheChangeEndpointsAnswer404WhileTheBudgetFeatureIsOff()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" },
            MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = Guid.NewGuid();

        HttpResponseMessage[] responses =
        [
            await StageAsync(client, year, id, Dated(id, 6, 900m)),
            await EditAsync(client, year, id, id, new { month = 8 }),
            await client.DeleteAsync(ChangeUrl(year, id, id), Cancellation)
        ];

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    // ---- requests

    private static StageProposalChangeRequest Dated(Guid? lineId, int? month, decimal? amount) =>
        new(ProposalChangeKind.DatedChange, lineId, month, amount);

    private static StageProposalChangeRequest WhoPays(Guid? lineId, int? month, IReadOnlyList<PayerDto>? payers) =>
        new(ProposalChangeKind.PayersChange, lineId, month, Payers: payers);

    private static StageProposalChangeRequest EventAmount(Guid lineId, int month, decimal amount) =>
        new(ProposalChangeKind.EventAmount, lineId, month, amount);

    private static StageProposalChangeRequest Override(Guid? lineId, int? month, decimal? amount) =>
        new(ProposalChangeKind.Override, lineId, month, amount);

    private static StageProposalChangeRequest Yearly(Guid? lineId, int? month, decimal? percent = null, decimal? amount = null) =>
        new(ProposalChangeKind.YearlyChange, lineId, month, amount, percent);

    private static StageProposalChangeRequest Seasonal(Guid? lineId, int[]? months, decimal? percent = null, decimal? amount = null) =>
        new(ProposalChangeKind.SeasonalVariation, lineId, Amount: amount, Percent: percent, Months: months);

    private static StageProposalChangeRequest RentalShare(Guid? lineId, Guid? unitId, int? month, decimal? percent) =>
        new(ProposalChangeKind.RentalShareChange, lineId, month, Percent: percent, RentalUnitId: unitId);

    private static StageProposalChangeRequest Follow(Guid? lineId, decimal rate, Guid? baseLineId) =>
        new(ProposalChangeKind.PercentageChange, lineId, Percentage: new PercentageValue(rate, baseLineId));

    private static StageProposalChangeRequest Conditional(Guid? lineId, Guid? triggerId, decimal? percent = null, decimal? amount = null) =>
        new(ProposalChangeKind.ConditionalChange, lineId, Amount: amount, Percent: percent, TriggerId: triggerId);

    private static StageProposalChangeRequest PaysOnce(Guid? lineId, Guid? triggerId, IReadOnlyList<PayerDto>? payers) =>
        new(ProposalChangeKind.TriggeredPayers, lineId, TriggerId: triggerId, Payers: payers);

    private static StageProposalChangeRequest ShareOnce(Guid? lineId, Guid? triggerId, Guid? unitId, decimal? percent) =>
        new(ProposalChangeKind.TriggeredRentalShare, lineId, Percent: percent, TriggerId: triggerId, RentalUnitId: unitId);

    private static StageProposalChangeRequest Removal(Guid? lineId, RemovedChangeDto? removes) =>
        new(ProposalChangeKind.Removal, lineId, Removes: removes);

    private static StageProposalChangeRequest NewTrigger(string? name, int? month) =>
        new(ProposalChangeKind.NewTrigger, Month: month, Name: name);

    private static StageProposalChangeRequest ChangeTrigger(Guid? triggerId, int? month = null, string? name = null) =>
        new(ProposalChangeKind.TriggerChange, Month: month, TriggerId: triggerId, Name: name);

    private static StageProposalChangeRequest NewLine(
        Setup s,
        string name,
        Guid? categoryId = null,
        Guid? payer = null,
        int share = 100,
        bool withBeneficiary = true,
        bool payslip = false,
        bool rentalUnit = false) =>
        new(
            ProposalChangeKind.NewLine,
            Line: new AddLineRequest(
                categoryId ?? s.Home.Id,
                name,
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(payer ?? s.Member.Id.Value, share)],
                withBeneficiary ? new BeneficiaryDto(Household: true) : null,
                CanBeCut: true,
                RentalUnitId: rentalUnit ? Guid.NewGuid() : null,
                PayslipId: payslip ? Guid.NewGuid() : null,
                PayslipKind: payslip ? Menlo.Lib.Budget.Entities.PayslipKind.Earning : null));

    // ---- helpers

    // Adds a change of a kind to the plan, and answers what a removal of it names
    private static async Task<RemovedChangeDto> AddPlanChangeAsync(HttpClient client, int year, Setup s, ProposalChangeKind kind)
    {
        string water = $"/api/budgets/{year}/lines/{s.Water.Id}";
        (HttpResponseMessage added, bool byMonth) = kind switch
        {
            ProposalChangeKind.Override => (await client.PutAsJsonAsync($"{water}/overrides/9", new OverrideRequest(1234m), Cancellation), true),
            ProposalChangeKind.EventAmount => (await client.PutAsJsonAsync($"/api/budgets/{year}/lines/{s.Service.Id}/event-amounts/9", new EventAmountRequest(1234m), Cancellation), true),
            ProposalChangeKind.YearlyChange => (await client.PostAsJsonAsync($"{water}/yearly-changes", new YearlyChangeRequest(7, 7m, null), Cancellation), false),
            ProposalChangeKind.SeasonalVariation => (await client.PostAsJsonAsync($"{water}/seasonal-variations", new SeasonalVariationRequest([6, 7], null, 50m), Cancellation), false),
            ProposalChangeKind.TriggeredPayers => (await client.PostAsJsonAsync($"{water}/triggered-payers", new TriggeredPayersRequest(s.School.Id, [new PayerDto(s.Member.Id.Value, 100)]), Cancellation), false),
            ProposalChangeKind.TriggeredRentalShare => (await client.PostAsJsonAsync(
                $"{water}/triggered-rental-shares",
                new TriggeredRentalShareRequest(s.School.Id, (await AddRentalUnitAsync(client)).Id, 40m),
                Cancellation), false),
            _ => (await client.PostAsJsonAsync($"{water}/conditional-changes", new ConditionalChangeRequest(s.School.Id, 10m, null), Cancellation), false)
        };
        added.EnsureSuccessStatusCode();

        return byMonth
            ? new RemovedChangeDto(kind, 9)
            : new RemovedChangeDto(kind, Id: (await added.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("id").GetGuid());
    }

    private static async Task<RentalUnitDto> AddRentalUnitAsync(HttpClient client)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/rental-units", new CreateRentalUnitRequest($"Unit {Guid.NewGuid():N}"), Cancellation);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task FollowAsync(HttpClient client, int year, Guid lineId, PercentageValue percentage) =>
        (await client.PatchAsJsonAsync($"/api/budgets/{year}/lines/{lineId}", new { percentage = new { percentage.Rate, percentage.BaseLineId } }, Json, Cancellation))
            .EnsureSuccessStatusCode();

    private static async Task<PayslipDto> AddPayslipAsync(HttpClient client, int year, User member)
    {
        HttpResponseMessage added = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payslips", new CreatePayslipRequest(member.Id.Value, "Main job"), Cancellation);
        added.EnsureSuccessStatusCode();
        return (await added.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<PlanLineDto[]> PreviewedLinesAsync(HttpClient client, int year, Guid proposalId) =>
        [.. (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan?proposals={proposalId}", Json, Cancellation))
            .ShouldNotBeNull().Categories.SelectMany(c => c.Lines)];

    private static async Task<IReadOnlyList<TriggerDto>> TriggersAsync(HttpClient client, int year) =>
        (await client.GetFromJsonAsync<IReadOnlyList<TriggerDto>>($"/api/budgets/{year}/triggers", Json, Cancellation)).ShouldNotBeNull();

    // A line as the household's view and a month's table show it with a proposal previewed
    private static async Task<(ViewLineDto Household, MonthLineDto Month)> ViewedAsync(
        PostgresTestWebApplicationFactory factory,
        int year,
        int month,
        Guid lineId,
        Guid proposalId)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        BudgetViewDto household = (await scope.ServiceProvider.GetRequiredService<BudgetViewHandlers>()
            .GetHouseholdAsync(year, Cancellation, [proposalId])).Value;
        MonthTableDto table = (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>()
            .GetMonthAsync(year, month, Cancellation, [proposalId])).Value;

        return (household.Lines.Single(l => l.LineId == lineId), table.LineTypes.SelectMany(g => g.Lines).Single(l => l.Id == lineId));
    }

    private static string ChangeUrl(int year, Guid proposalId, Guid changeId) =>
        $"/api/budgets/{year}/proposals/{proposalId}/changes/{changeId}";

    private static Task<HttpResponseMessage> StageAsync(HttpClient client, int year, Guid proposalId, StageProposalChangeRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/proposals/{proposalId}/changes", request, Json, Cancellation);

    private static Task<HttpResponseMessage> EditAsync(HttpClient client, int year, Guid proposalId, Guid changeId, object body) =>
        client.PatchAsJsonAsync(ChangeUrl(year, proposalId, changeId), body, Json, Cancellation);

    private static async Task<ProposalChangeDto> StagedAsync(HttpClient client, int year, Guid proposalId, StageProposalChangeRequest request)
    {
        HttpResponseMessage response = await StageAsync(client, year, proposalId, request);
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

    private static async Task<ProposalDto> ListedAsync(HttpClient client, int year, Guid proposalId)
    {
        IReadOnlyList<ProposalDto> all = (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year}/proposals", Json, Cancellation)).ShouldNotBeNull();
        return all.Single(p => p.Id == proposalId);
    }

    private static async Task<PlanDto> GetPlanAsync(HttpClient client, int year)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/plan", Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<Line> StoredLineAsync(PostgresTestWebApplicationFactory factory, int year, Guid lineId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
        return budget.Lines.Single(l => l.Id.Value == lineId);
    }

    private static async Task<int> StoredChangeCountAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
        return budget.Proposals.Sum(p => p.Changes.Count);
    }

    private static Task<User> OtherMemberAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"other-{Guid.NewGuid():N}@menlo.app",
            displayName: "Other Member");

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
            displayName: "Proposal Change Member");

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

    // Two plans are the same when every line shows the same months, layers and changes
    private sealed class PlanComparer : IEqualityComparer<PlanDto>
    {
        public bool Equals(PlanDto? x, PlanDto? y) => JsonSerializer.Serialize(x, Json) == JsonSerializer.Serialize(y, Json);

        public int GetHashCode(PlanDto obj) => JsonSerializer.Serialize(obj, Json).GetHashCode(StringComparison.Ordinal);
    }
}
