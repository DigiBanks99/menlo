using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The actuals in <c>GET /api/budgets/{year}/plan</c> against a real PostgreSQL database, with payments created
/// through the persistence seam: the sum of the payment splits on each line and month, and the unsorted splits on each
/// category.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPlanActualsEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ALinesActualIsTheSumOfItsSplitsInEachMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, LineDto rates, User member) = await SetUpHomeAsync(factory, client, year);
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 3, (water.Id, null, 600.25m), (rates.Id, null, 100m));
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 3, (water.Id, null, 400m));
        await RecordAsync(factory, year, member, PaymentKind.Refund, 3, (water.Id, null, 100m));
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 4, (water.Id, null, 50m));

        PlanDto plan = await GetPlanAsync(client, year);

        PlanLineDto waterLine = LineOf(plan, home, water);
        PlanLineDto ratesLine = LineOf(plan, home, rates);

        ItShouldSumTheSplitsOnTheLineInEachMonth();
        ItShouldCountARefundAgainstTheLine();
        ItShouldLeaveMonthsWithNothingRecordedEmpty();
        ItShouldKeepEachLinesSplitsApart();

        void ItShouldSumTheSplitsOnTheLineInEachMonth() => waterLine.Actuals.ShouldNotBeNull()[3].ShouldBe(50m);

        void ItShouldCountARefundAgainstTheLine() => waterLine.Actuals![2].ShouldBe(900.25m);

        void ItShouldLeaveMonthsWithNothingRecordedEmpty() => waterLine.Actuals!
            .Select((actual, index) => (actual, month: index + 1))
            .Where(m => m.month is not (3 or 4))
            .ShouldAllBe(m => m.actual == null);

        void ItShouldKeepEachLinesSplitsApart() => ratesLine.Actuals.ShouldNotBeNull().Count(a => a is not null).ShouldBe(1);
    }

    [Test]
    public async Task ACapturedZeroIsAnActualAndNothingRecordedIsNot()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, LineDto rates, User member) = await SetUpHomeAsync(factory, client, year);
        await RecordNothingThisMonthAsync(factory, year, member, water.Id, 3);

        PlanDto plan = await GetPlanAsync(client, year);

        ItShouldCountTheCapturedZero();
        ItShouldNotCountAMonthNothingWasRecordedIn();

        void ItShouldCountTheCapturedZero() => LineOf(plan, home, water).Actuals.ShouldNotBeNull()[2].ShouldBe(0m);

        void ItShouldNotCountAMonthNothingWasRecordedIn() => LineOf(plan, home, rates).Actuals.ShouldNotBeNull().ShouldAllBe(a => a == null);
    }

    [Test]
    public async Task UnsortedSplitsAreSummedPerCategoryAndMonthAndNotCountedOnTheLines()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 6, (null, home.Id, 300m), (water.Id, null, 700m));
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 6, (null, home.Id, 200m));
        await RecordAsync(factory, year, member, PaymentKind.Refund, 6, (null, home.Id, 50m));

        PlanDto plan = await GetPlanAsync(client, year);

        PlanCategoryDto category = plan.Categories.Single(c => c.Id == home.Id);

        ItShouldSumTheUnsortedSplitsForTheMonth();
        ItShouldLeaveOtherMonthsEmpty();
        ItShouldKeepUnsortedAmountsOffTheLines();

        void ItShouldSumTheUnsortedSplitsForTheMonth() => category.Unsorted.ShouldNotBeNull()[5].ShouldBe(450m);

        void ItShouldLeaveOtherMonthsEmpty() => category.Unsorted!.Where((_, index) => index != 5).ShouldAllBe(a => a == null);

        void ItShouldKeepUnsortedAmountsOffTheLines() => LineOf(plan, home, water).Actuals.ShouldNotBeNull()[5].ShouldBe(700m);
    }

    [Test]
    public async Task ACategoryWithNoUnsortedSplitHasNoUnsortedAmounts()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 2, (water.Id, null, 10m));

        PlanDto plan = await GetPlanAsync(client, year);

        plan.Categories.Single(c => c.Id == home.Id).Unsorted.ShouldBeNull();
    }

    [Test]
    public async Task AYearWithNoPaymentsHasNoActuals()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _, _) = await SetUpHomeAsync(factory, client, year);

        PlanDto plan = await GetPlanAsync(client, year);

        LineOf(plan, home, water).Actuals.ShouldNotBeNull().ShouldAllBe(a => a == null);
    }

    private static PlanLineDto LineOf(PlanDto plan, CategoryDto category, LineDto line) =>
        plan.Categories.Single(c => c.Id == category.Id).Lines.Single(l => l.Id == line.Id);

    private static async Task<(CategoryDto Home, LineDto Water, LineDto Rates, User Member)> SetUpHomeAsync(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year)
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
            displayName: "Budget Test Member");

        return (home, await AddLineAsync(client, year, home, member, "Water"), await AddLineAsync(client, year, home, member, "Rates"), member);
    }

    private static async Task<LineDto> AddLineAsync(HttpClient client, int year, CategoryDto category, User payer, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                category.Id,
                name,
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(payer.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task RecordAsync(
        PostgresTestWebApplicationFactory factory,
        int year,
        User member,
        PaymentKind kind,
        int month,
        params (Guid? LineId, Guid? CategoryId, decimal Amount)[] splits)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        Payment payment = Payment.Record(budget, new NewPayment(
            kind,
            new DateOnly(year, month, 14),
            Money.Create(splits.Sum(s => s.Amount), "ZAR").Value,
            member.Id,
            null,
            [
                .. splits.Select(s => new NewPaymentSplit(
                    s.LineId is { } line ? new LineId(line) : null,
                    s.CategoryId is { } category ? new CategoryId(category) : null,
                    Money.Create(s.Amount, "ZAR").Value))
            ])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }

    private static async Task RecordNothingThisMonthAsync(
        PostgresTestWebApplicationFactory factory,
        int year,
        User member,
        Guid lineId,
        int month)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        context.Payments.Add(Payment.RecordNothingThisMonth(budget, new LineId(lineId), month, member.Id, somethingRecorded: false).Value);
        await context.SaveChangesAsync(Cancellation);
    }

    private static async Task<PlanDto> GetPlanAsync(HttpClient client, int year)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/plan", Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation)).ShouldNotBeNull();
    }
}
