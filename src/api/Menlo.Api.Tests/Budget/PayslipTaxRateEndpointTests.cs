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
/// A payslip tax line's rate, set through <c>PATCH /api/budgets/{year}/lines/{id}</c>, against a real PostgreSQL
/// database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class PayslipTaxRateEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberSetsChangesAndClearsATaxRate()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);

        HttpResponseMessage set = await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": 25}""");
        LineDto? setLine = await set.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        PlanLineDto afterSet = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        PayslipDto afterSetPayslip = await PayslipAsync(client, setup);
        HttpResponseMessage changed = await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": 12.3456}""");
        PlanLineDto afterChange = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        HttpResponseMessage untouched = await PatchAsync(client, setup, setup.Tax.Id, """{"name": "PAYE"}""");
        LineDto? untouchedLine = await untouched.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        HttpResponseMessage cleared = await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": null}""");
        LineDto? clearedLine = await cleared.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation);
        PlanLineDto afterClear = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        PayslipDto afterClearPayslip = await PayslipAsync(client, setup);

        ItShouldSetTheRateAndPlanItOfTheGross();
        ItShouldFollowWithNetPay();
        ItShouldChangeTheRate();
        ItShouldLeaveTheRateWhenTheRequestLeavesItOut();
        ItShouldClearTheRateAndReturnToTheLinesOwnAmounts();

        void ItShouldSetTheRateAndPlanItOfTheGross() => set.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => setLine.ShouldNotBeNull().TaxRate.ShouldBe(25m),
            _ => afterSet.TaxRate.ShouldBe(25m),
            _ => afterSet.Months.ShouldAllBe(m => m == 10_000m));

        void ItShouldFollowWithNetPay() => afterSetPayslip.NetPayPlan.ShouldAllBe(m => m.Amount == 30_000m);

        void ItShouldChangeTheRate() => ((int)changed.StatusCode, afterChange.TaxRate, afterChange.Months[11])
            .ShouldBe((200, 12.3456m, 4_938.24m));

        void ItShouldLeaveTheRateWhenTheRequestLeavesItOut() => untouchedLine.ShouldNotBeNull().TaxRate.ShouldBe(12.3456m);

        void ItShouldClearTheRateAndReturnToTheLinesOwnAmounts() => cleared.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => clearedLine.ShouldNotBeNull().TaxRate.ShouldBeNull(),
            _ => afterClear.TaxRate.ShouldBeNull(),
            _ => afterClear.Months.ShouldAllBe(m => m == 7_000m),
            _ => afterClearPayslip.NetPayPlan.ShouldAllBe(m => m.Amount == 33_000m));
    }

    [Test]
    public async Task ARateThatIsWrongIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);

        HttpResponseMessage tooHigh = await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": 100.5}""");
        HttpResponseMessage negative = await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": -1}""");
        HttpResponseMessage tooPrecise = await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": 12.34567}""");
        HttpResponseMessage notANumber = await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": "high"}""");
        HttpResponseMessage notTax = await PatchAsync(client, setup, setup.Earning.Id, """{"taxRate": 10}""");
        HttpResponseMessage noLine = await PatchAsync(client, setup, Guid.NewGuid(), """{"taxRate": 10}""");

        ItShouldRefuseARateOutsideZeroToOneHundredOrWithTooManyDecimals();
        ItShouldRefuseALineThatIsNotATaxLine();
        ItShouldNotFindAMissingLine();
        (await PlanLineAsync(client, setup.Year, setup.Tax.Id)).TaxRate.ShouldBeNull();

        void ItShouldRefuseARateOutsideZeroToOneHundredOrWithTooManyDecimals() => new[] { tooHigh, negative, tooPrecise, notANumber }
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);

        void ItShouldRefuseALineThatIsNotATaxLine() => notTax.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        void ItShouldNotFindAMissingLine() => noLine.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        string code = await CodeAsync(tooHigh);
        code.ShouldBe("Budget.InvalidTaxRate");
        (await CodeAsync(notTax)).ShouldBe("Budget.TaxRateNotTaxLine");
    }

    [Test]
    public async Task ARatedLineTakesNoCommitsYearlyChangesSeasonalVariationsOrConditionalChanges()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetupAsync(factory, client, earning: 40_000, tax: 7_000);
        (await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": 25}""")).EnsureSuccessStatusCode();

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
        (await PatchAsync(client, setup, setup.Tax.Id, """{"taxRate": 25}""")).EnsureSuccessStatusCode();

        HttpResponseMessage commit = await client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/commits", new CommitRequest(7, [new LineAmountDto(setup.Earning.Id, 50_000m)]), Cancellation);
        PlanLineDto tax = await PlanLineAsync(client, setup.Year, setup.Tax.Id);
        PayslipDto payslip = await PayslipAsync(client, setup);

        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        tax.Months.ShouldBe([.. Enumerable.Repeat(10_000m, 6), .. Enumerable.Repeat(12_500m, 6)]);
        payslip.NetPayPlan.Select(m => m.Amount).ShouldBe([.. Enumerable.Repeat(30_000m, 6), .. Enumerable.Repeat(37_500m, 6)]);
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
        HttpClient client, int year, PayslipDto payslip, string name, LineDirection direction, PayslipKind kind)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(payslip.NetPay.CategoryId, name, direction, LineType.Fixed, null, null, PayslipId: payslip.Id, PayslipKind: kind),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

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

    private static async Task<string> CodeAsync(HttpResponseMessage response)
    {
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return problem.RootElement.GetProperty("code").GetString()!;
    }
}
