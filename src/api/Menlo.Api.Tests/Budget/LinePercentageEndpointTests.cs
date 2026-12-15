using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// A line's percentage, set through <c>PATCH /api/budgets/{year}/lines/{id}</c>, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class LinePercentageEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberSetsChangesAndClearsAPercentageOfAPayslipsGross()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);

        HttpResponseMessage set = await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, 25m));
        LineDto? setLine = await set.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        PlanLineDto afterSet = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        PayslipDto afterSetPayslip = await PayslipAsync(client, setup);
        HttpResponseMessage changed = await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, 12.3456m));
        PlanLineDto afterChange = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        HttpResponseMessage untouched = await PatchAsync(client, setup, setup.Tax.Id, """{"name": "PAYE"}""");
        LineDto? untouchedLine = await untouched.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        HttpResponseMessage cleared = await PatchAsync(client, setup, setup.Tax.Id, """{"percentage": null}""");
        LineDto? clearedLine = await cleared.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        PlanLineDto afterClear = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        PayslipDto afterClearPayslip = await PayslipAsync(client, setup);

        ItShouldSetThePercentageAndPlanItOfTheGross();
        ItShouldFollowWithNetPay();
        ItShouldChangeThePercentage();
        ItShouldKeepThePercentageWhenTheRequestLeavesItOut();
        ItShouldClearThePercentageAndKeepWhatTheLinePlanned();

        void ItShouldSetThePercentageAndPlanItOfTheGross() => set.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => setLine.ShouldNotBeNull().Percentage.ShouldBe(new PercentageDto(25m, null, setup.Payslip.Id, "Main job gross")),
            _ => afterSet.Percentage.ShouldBe(new PercentageDto(25m, null, setup.Payslip.Id, "Main job gross")),
            _ => afterSet.Months.ShouldAllBe(m => m == 10_000m));

        void ItShouldFollowWithNetPay() => afterSetPayslip.NetPayPlan.ShouldAllBe(m => m.Amount == 30_000m);

        void ItShouldChangeThePercentage() => ((int)changed.StatusCode, afterChange.Percentage?.Rate, afterChange.Months[11])
            .ShouldBe((200, 12.3456m, 4_938.24m));

        void ItShouldKeepThePercentageWhenTheRequestLeavesItOut() => untouchedLine.ShouldNotBeNull().Percentage.ShouldNotBeNull().Rate.ShouldBe(12.3456m);

        void ItShouldClearThePercentageAndKeepWhatTheLinePlanned() => cleared.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => clearedLine.ShouldNotBeNull().Percentage.ShouldBeNull(),
            _ => afterClear.Percentage.ShouldBeNull(),
            _ => afterClear.Months.ShouldAllBe(m => m == 4_938.24m),
            _ => afterClearPayslip.NetPayPlan.ShouldAllBe(m => m.Amount == 35_061.76m));
    }

    [Test]
    public async Task AMemberFollowsAnotherLineAndTheLineMovesWithIt()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);

        HttpResponseMessage set = await PatchAsync(client, setup, setup.Tax.Id, LineOf(10m, setup.Earning.Id));
        LineDto? setLine = await set.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        PlanLineDto plan = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        LineDto read = (await client.GetFromJsonAsync<LineDto>($"/api/budgets/{setup.Year}/lines/{setup.Tax.Id}", Json, Cancellation)).ShouldNotBeNull();
        HttpResponseMessage commit = await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/commits", new CommitRequest(7, [new LineAmountDto(setup.Earning.Id, 50_000m)]), Cancellation);
        PlanLineDto afterCommit = await PlanLineAsync(client, setup.Year, setup.Tax.Id);

        PercentageDto expected = new(10m, setup.Earning.Id, null, "Salary");
        ItShouldShowTheLineBase();
        ItShouldPlanThePercentageOfTheBase();
        ItShouldFollowTheBaseFromTheMonthItChanges();

        void ItShouldShowTheLineBase() => set.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => setLine.ShouldNotBeNull().Percentage.ShouldBe(expected),
            _ => read.Percentage.ShouldBe(expected),
            _ => plan.Percentage.ShouldBe(expected));

        void ItShouldPlanThePercentageOfTheBase() => plan.Months.ShouldAllBe(m => m == 4_000m);

        void ItShouldFollowTheBaseFromTheMonthItChanges() => commit.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => afterCommit.Months.ShouldBe([.. Enumerable.Repeat(4_000m, 6), .. Enumerable.Repeat(5_000m, 6)]));
    }

    [Test]
    public async Task APercentageThatIsWrongIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);
        string earning = setup.Earning.Id.ToString();

        HttpResponseMessage tooHigh = await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, 100.5m));
        HttpResponseMessage negative = await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, -1m));
        HttpResponseMessage tooPrecise = await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, 12.34567m));
        HttpResponseMessage notANumber = await PatchAsync(client, setup, setup.Tax.Id, $$$"""{"percentage": {"rate": "high", "basePayslipId": "{{{setup.Payslip.Id}}}"}}""");
        HttpResponseMessage notAnObject = await PatchAsync(client, setup, setup.Tax.Id, """{"percentage": 25}""");
        HttpResponseMessage noRate = await PatchAsync(client, setup, setup.Tax.Id, $$$"""{"percentage": {"basePayslipId": "{{{setup.Payslip.Id}}}"}}""");
        HttpResponseMessage noBase = await PatchAsync(client, setup, setup.Tax.Id, """{"percentage": {"rate": 10}}""");
        HttpResponseMessage twoBases = await PatchAsync(client, setup, setup.Tax.Id, $$$"""{"percentage": {"rate": 10, "baseLineId": "{{{earning}}}", "basePayslipId": "{{{setup.Payslip.Id}}}"}}""");
        HttpResponseMessage noLine = await PatchAsync(client, setup, Guid.NewGuid(), GrossOf(setup, 10m));
        HttpResponseMessage missingBaseLine = await PatchAsync(client, setup, setup.Tax.Id, LineOf(10m, Guid.NewGuid()));
        HttpResponseMessage missingBasePayslip = await PatchAsync(client, setup, setup.Tax.Id, $$$"""{"percentage": {"rate": 10, "basePayslipId": "{{{Guid.NewGuid()}}}"}}""");

        ItShouldRefuseARateOutsideZeroToOneHundredOrWithTooManyDecimals();
        ItShouldRefuseAnythingThatIsNotARateWithExactlyOneBase();
        ItShouldNotFindAMissingLineOrABaseThatIsNotInTheBudget();
        (await PlanLineAsync(client, setup.Year, setup.Tax.Id)).Percentage.ShouldBeNull();

        void ItShouldRefuseARateOutsideZeroToOneHundredOrWithTooManyDecimals() => new[] { tooHigh, negative, tooPrecise, notANumber }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);

        void ItShouldRefuseAnythingThatIsNotARateWithExactlyOneBase() => new[] { notAnObject, noRate, noBase, twoBases }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);

        void ItShouldNotFindAMissingLineOrABaseThatIsNotInTheBudget() => new[] { noLine, missingBaseLine, missingBasePayslip }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);

        (await CodeAsync(tooHigh)).ShouldBe("Budget.InvalidPercentage");
        (await CodeAsync(noBase)).ShouldBe("Budget.InvalidPercentage");
        (await CodeAsync(twoBases)).ShouldBe("Budget.InvalidPercentage");
        (await CodeAsync(missingBaseLine)).ShouldBe("Budget.LineNotFound");
        (await CodeAsync(missingBasePayslip)).ShouldBe("Budget.PayslipNotFound");
    }

    [Test]
    public async Task ACycleAnEventLineAsFollowerOrRemovingAFollowedLineIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);
        LineDto service = await AddLineAsync(client, setup.Year, setup.Payslip, "Car service", LineDirection.Expense, kind: null, LineType.Event);
        (await PatchAsync(client, setup, setup.Tax.Id, LineOf(10m, setup.Earning.Id))).EnsureSuccessStatusCode();

        HttpResponseMessage cycle = await PatchAsync(client, setup, setup.Earning.Id, LineOf(10m, setup.Tax.Id));
        HttpResponseMessage self = await PatchAsync(client, setup, setup.Tax.Id, LineOf(10m, setup.Tax.Id));
        HttpResponseMessage eventFollower = await PatchAsync(client, setup, service.Id, LineOf(10m, setup.Earning.Id));
        HttpResponseMessage removeBase = await client.DeleteAsync($"/api/budgets/{setup.Year}/lines/{setup.Earning.Id}", Cancellation);

        new[] { cycle, self, eventFollower, removeBase }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        (await CodeAsync(cycle)).ShouldBe("Budget.PercentageCycle");
        (await CodeAsync(self)).ShouldBe("Budget.PercentageCycle");
        (await CodeAsync(eventFollower)).ShouldBe("Budget.EventLineCannotFollow");
        (await CodeAsync(removeBase)).ShouldBe("Budget.LineHasFollowers");
        (await DetailAsync(removeBase)).ShouldContain("PAYE follows Salary");
    }

    [Test]
    public async Task APercentageLineTakesNoCommitsYearlyChangesSeasonalVariationsOrConditionalChanges()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);
        (await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, 25m))).EnsureSuccessStatusCode();

        HttpResponseMessage commit = await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/commits", new CommitRequest(1, [new LineAmountDto(setup.Tax.Id, 1m)]), Cancellation);
        HttpResponseMessage yearly = await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/lines/{setup.Tax.Id}/yearly-changes", new YearlyChangeRequest(6, 10m, null), Cancellation);
        HttpResponseMessage seasonal = await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/lines/{setup.Tax.Id}/seasonal-variations", new SeasonalVariationRequest([6], 10m, null), Cancellation);

        new[] { commit, yearly, seasonal }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        (await CodeAsync(commit)).ShouldBe("Budget.LineIsCalculated");
        (await CodeAsync(yearly)).ShouldBe("Budget.LineIsCalculated");
        (await CodeAsync(seasonal)).ShouldBe("Budget.LineIsCalculated");
    }

    [Test]
    public async Task ACommitToAnEarningsLineChangesTaxAndNetPayInThePlan()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);
        (await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, 25m))).EnsureSuccessStatusCode();

        HttpResponseMessage commit = await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/commits", new CommitRequest(7, [new LineAmountDto(setup.Earning.Id, 50_000m)]), Cancellation);
        PlanLineDto tax = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        PayslipDto payslip = await PayslipAsync(client, setup);

        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        tax.Months.ShouldBe([.. Enumerable.Repeat(10_000m, 6), .. Enumerable.Repeat(12_500m, 6)]);
        payslip.NetPayPlan.Select(m => m.Amount).ShouldBe([.. Enumerable.Repeat(30_000m, 6), .. Enumerable.Repeat(37_500m, 6)]);
    }

    [Test]
    public async Task APlanReadWithAProposalSwitchedOnShowsTaxAndNetPayFollowTheProposedRaiseAndStoresNothing()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);
        (await PatchAsync(client, setup, setup.Tax.Id, GrossOf(setup, 25m))).EnsureSuccessStatusCode();
        HttpResponseMessage created = await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/proposals", new CreateProposalRequest("Raise"), Cancellation);
        created.EnsureSuccessStatusCode();
        ProposalDto proposal = (await created.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/proposals/{proposal.Id}/changes",
            new StageProposalChangeRequest(ProposalChangeKind.DatedChange, setup.Earning.Id, 7, 50_000m),
            Json,
            Cancellation)).EnsureSuccessStatusCode();

        PlanDto preview = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{setup.Year}/plan?proposals={proposal.Id}", Json, Cancellation)).ShouldNotBeNull();
        PlanLineDto tax = await PlanLineAsync(client, setup.Year, setup.Tax.Id);

        PlanLineDto previewedTax = preview.Categories.SelectMany(c => c.Lines).Single(l => l.Id == setup.Tax.Id);
        previewedTax.Months.ShouldBe([.. Enumerable.Repeat(10_000m, 6), .. Enumerable.Repeat(12_500m, 6)]);
        previewedTax.StoredMonths.ShouldBe(Enumerable.Repeat(10_000m, 12));
        previewedTax.MonthLayers.ShouldNotBeNull().Where(m => m.Proposed).Select(m => m.Month).ShouldBe([7, 8, 9, 10, 11, 12]);
        PlanLineDto previewedNetPay = preview.Categories.SelectMany(c => c.Lines).Single(l => l.Id == setup.Payslip.NetPay.Id);
        previewedNetPay.Months.ShouldBe([.. Enumerable.Repeat(30_000m, 6), .. Enumerable.Repeat(37_500m, 6)]);
        tax.Months.ShouldAllBe(m => m == 10_000m);
    }

    private sealed record Setup(int Year, PayslipDto Payslip, LineDto Earning, LineDto Tax);

    private static async Task<Setup> SetupAsync(PostgresTestWebApplicationFactory factory, HttpClient client, decimal earning, decimal tax)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User wilma = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");
        HttpResponseMessage created = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payslips", new CreatePayslipRequest(wilma.Id.Value, "Main job"), Cancellation);
        created.EnsureSuccessStatusCode();
        PayslipDto payslip = (await created.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();
        LineDto earningLine = await AddLineAsync(client, year, payslip, "Salary", LineDirection.Income, PayslipKind.Earning);
        LineDto taxLine = await AddLineAsync(client, year, payslip, "PAYE", LineDirection.Expense, PayslipKind.Tax);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(1, [new LineAmountDto(earningLine.Id, earning), new LineAmountDto(taxLine.Id, tax)]),
            Cancellation)).EnsureSuccessStatusCode();

        return new Setup(year, payslip, earningLine, taxLine);
    }

    private static async Task<LineDto> AddLineAsync(
        HttpClient client, int year, PayslipDto payslip, string name, LineDirection direction, PayslipKind? kind, LineType lineType = LineType.Fixed)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(payslip.NetPay.CategoryId, name, direction, lineType, kind is null ? [new PayerDto(payslip.OwnerId, 100)] : null, kind is null ? new BeneficiaryDto(Household: true) : null, PayslipId: kind is null ? null : payslip.Id, PayslipKind: kind),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static string GrossOf(Setup setup, decimal rate) =>
        $$$"""{"percentage": {"rate": {{{rate.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}, "basePayslipId": "{{{setup.Payslip.Id}}}"}}""";

    private static string LineOf(decimal rate, Guid baseLineId) =>
        $$$"""{"percentage": {"rate": {{{rate.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}, "baseLineId": "{{{baseLineId}}}"}}""";

    private static Task<HttpResponseMessage> PatchAsync(HttpClient client, Setup setup, Guid lineId, string body) =>
        client.PatchAsync(
            $"/api/budgets/{setup.Year}/lines/{lineId}",
            new StringContent(body, Encoding.UTF8, "application/json"),
            Cancellation);

    private static async Task<PlanLineDto> PlanLineAsync(HttpClient client, int year, Guid lineId)
    {
        PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation)).ShouldNotBeNull();
        return plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId);
    }

    private static async Task<PayslipDto> PayslipAsync(HttpClient client, Setup setup) =>
        (await client.GetFromJsonAsync<PayslipDto>($"/api/budgets/{setup.Year}/payslips/{setup.Payslip.Id}", Json, Cancellation)).ShouldNotBeNull();

    private static async Task<string> DetailAsync(HttpResponseMessage response)
    {
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return problem.RootElement.GetProperty("detail").GetString()!;
    }

    private static async Task<string> CodeAsync(HttpResponseMessage response)
    {
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return problem.RootElement.GetProperty("code").GetString()!;
    }
}
