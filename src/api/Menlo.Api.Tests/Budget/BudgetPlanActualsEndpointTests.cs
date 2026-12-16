using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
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
        ItShouldStandInOnlyWhereNothingIsRecorded();
        ItShouldKeepEachLinesSplitsApart();

        void ItShouldSumTheSplitsOnTheLineInEachMonth() => waterLine.Actuals.ShouldNotBeNull()[3].ShouldBe(50m);

        void ItShouldCountARefundAgainstTheLine() => waterLine.Actuals![2].ShouldBe(900.25m);

        void ItShouldStandInOnlyWhereNothingIsRecorded() => waterLine.StandIns.ShouldNotBeNull()
            .Select((standIn, index) => (standIn, month: index + 1))
            .ShouldAllBe(m => m.standIn == (m.month != 3 && m.month != 4));

        void ItShouldKeepEachLinesSplitsApart() => ratesLine.StandIns.ShouldNotBeNull().Count(standIn => !standIn).ShouldBe(1);
    }

    [Test]
    public async Task ACapturedZeroIsRecordedSoItDoesNotStandIn()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, LineDto rates, User member) = await SetUpHomeAsync(factory, client, year);
        await RecordNothingThisMonthAsync(factory, year, member, water.Id, 3);

        PlanDto plan = await GetPlanAsync(client, year);

        ItShouldCountTheCapturedZero();
        ItShouldNotStandInForTheCapturedZero();
        ItShouldStandInWhereNothingWasRecorded();

        void ItShouldCountTheCapturedZero() => LineOf(plan, home, water).Actuals.ShouldNotBeNull()[2].ShouldBe(0m);

        void ItShouldNotStandInForTheCapturedZero() => LineOf(plan, home, water).StandIns.ShouldNotBeNull()[2].ShouldBeFalse();

        void ItShouldStandInWhereNothingWasRecorded() => LineOf(plan, home, rates).StandIns.ShouldNotBeNull().ShouldAllBe(standIn => standIn);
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
    public async Task AYearWithNoPaymentsHasEveryLinesPlanStandInForItsActual()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _, _) = await SetUpHomeAsync(factory, client, year);

        PlanDto plan = await GetPlanAsync(client, year);

        PlanLineDto line = LineOf(plan, home, water);

        line.StandIns.ShouldNotBeNull().ShouldAllBe(standIn => standIn);
        line.Actuals.ShouldNotBeNull().ShouldBe(line.Months.Select(m => (decimal?)m));
    }

    [Test]
    public async Task APlannedAmountStandsInWhereNothingIsRecordedAndARecordedMonthKeepsItsSplits()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _, User member) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 300m))).EnsureSuccessStatusCode();
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 6, (water.Id, null, 340m));
        await RecordNothingThisMonthAsync(factory, year, member, water.Id, 7);

        PlanLineDto line = LineOf(await GetPlanAsync(client, year), home, water);

        ItShouldStandInTheMonthsPlanWhereNothingIsRecorded();
        ItShouldKeepTheRecordedSplitsAndNotMarkThemAsStandIns();
        ItShouldCountACapturedZeroAsRecorded();

        void ItShouldStandInTheMonthsPlanWhereNothingIsRecorded()
        {
            line.Actuals.ShouldNotBeNull()[4].ShouldBe(300m);
            line.StandIns.ShouldNotBeNull()[4].ShouldBeTrue();
        }

        void ItShouldKeepTheRecordedSplitsAndNotMarkThemAsStandIns()
        {
            line.Actuals.ShouldNotBeNull()[5].ShouldBe(340m);
            line.StandIns.ShouldNotBeNull()[5].ShouldBeFalse();
        }

        void ItShouldCountACapturedZeroAsRecorded()
        {
            line.Actuals.ShouldNotBeNull()[6].ShouldBe(0m);
            line.StandIns.ShouldNotBeNull()[6].ShouldBeFalse();
        }
    }

    [Test]
    public async Task AnUnsortedSplitTurnsOffTheStandInsOfItsCategorysUnrecordedLinesInThatMonthOnly()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, LineDto rates, User member) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 300m), (rates.Id, 800m))).EnsureSuccessStatusCode();
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 6, (null, home.Id, 1100m), (water.Id, null, 290m));

        PlanDto plan = await GetPlanAsync(client, year);
        PlanLineDto sorted = LineOf(plan, home, water);
        PlanLineDto unrecorded = LineOf(plan, home, rates);

        ItShouldGiveAnUnrecordedLineNoActualInThatMonth();
        ItShouldKeepTheStandInInOtherMonths();
        ItShouldKeepALinesOwnSplitsInThatMonth();

        void ItShouldGiveAnUnrecordedLineNoActualInThatMonth()
        {
            unrecorded.Actuals.ShouldNotBeNull()[5].ShouldBeNull();
            unrecorded.StandIns.ShouldNotBeNull()[5].ShouldBeFalse();
        }

        void ItShouldKeepTheStandInInOtherMonths()
        {
            unrecorded.Actuals.ShouldNotBeNull()[4].ShouldBe(800m);
            unrecorded.StandIns.ShouldNotBeNull()[4].ShouldBeTrue();
            unrecorded.Actuals![6].ShouldBe(800m);
        }

        void ItShouldKeepALinesOwnSplitsInThatMonth() => sorted.Actuals.ShouldNotBeNull()[5].ShouldBe(290m);
    }

    [Test]
    public async Task EachMonthsBandComesFromARecordedActualAndTheCurrentMonthShowsOnlyWhatIsCertain()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _, User member) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 300m))).EnsureSuccessStatusCode();
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 3, (water.Id, null, 600m));
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 5, (water.Id, null, 400m));
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 6, (water.Id, null, 900m));

        IReadOnlyList<VarianceBand> bands = LineOf(await GetPlanAsync(client, year), home, water).Bands.ShouldNotBeNull();

        ItShouldJudgeACompletedMonthOnItsRecordedActual();
        ItShouldNotJudgeAStandIn();
        ItShouldShowAnExpenseAlreadyOverPlanInTheCurrentMonth();
        ItShouldNotJudgeAMonthAhead();

        void ItShouldJudgeACompletedMonthOnItsRecordedActual() => bands[2].ShouldBe(VarianceBand.WellWorse);

        void ItShouldNotJudgeAStandIn() => bands[3].ShouldBe(VarianceBand.NotKnown);

        void ItShouldShowAnExpenseAlreadyOverPlanInTheCurrentMonth() => bands[4].ShouldBe(VarianceBand.Worse);

        void ItShouldNotJudgeAMonthAhead() => bands[5].ShouldBe(VarianceBand.NotKnown);
    }

    [Test]
    public async Task AMonthIsReadAsATableOfLinesCategoriesAndTheNetWithTheirJudgements()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, LineDto rates, User member) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 300m), (rates.Id, 800m))).EnsureSuccessStatusCode();
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 5, (water.Id, null, 570m), (null, home.Id, 500m));

        MonthTableDto table = await GetMonthAsync(client, year, 5);

        MonthLineDto waterRow = table.LineTypes.Single(t => t.LineType == LineType.Fixed).Lines.Single(l => l.Id == water.Id);
        MonthLineDto ratesRow = table.LineTypes.Single(t => t.LineType == LineType.Fixed).Lines.Single(l => l.Id == rates.Id);
        MonthCategoryDto category = table.Categories.Single(c => c.Id == home.Id);

        ItShouldGiveTheLinesPlanActualAndVariance();
        ItShouldNotJudgeLinesUnderAnUnsortedSplit();
        ItShouldShowWhatIsUnsortedOnTheCategory();
        ItShouldLeaveTheNetGreyWhileTheMonthIsOpen();

        void ItShouldGiveTheLinesPlanActualAndVariance()
        {
            table.State.ShouldBe(BudgetMonthState.Current);
            waterRow.Planned.ShouldBe(300m);
            waterRow.Actual.ShouldBe(570m);
            waterRow.IsStandIn.ShouldBeFalse();
            waterRow.Variance.ShouldBe(270m);
            waterRow.YearToDateActual.ShouldBe(570m);
        }

        void ItShouldNotJudgeLinesUnderAnUnsortedSplit()
        {
            waterRow.Band.ShouldBe(VarianceBand.NotKnown);
            ratesRow.Actual.ShouldBeNull();
            ratesRow.Band.ShouldBe(VarianceBand.NotKnown);
        }

        void ItShouldShowWhatIsUnsortedOnTheCategory()
        {
            category.Unsorted.ShouldBe(500m);
            category.Text.ShouldBe("R500 unsorted");
        }

        void ItShouldLeaveTheNetGreyWhileTheMonthIsOpen() => table.Net.Band.ShouldBe(VarianceBand.NotKnown);
    }

    [Test]
    public async Task ACompletedMonthIsJudgedAndAMonthAheadIsNot()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water, _, User member) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, (water.Id, 300m))).EnsureSuccessStatusCode();
        await RecordAsync(factory, year, member, PaymentKind.ExpensePayment, 3, (water.Id, null, 600m));

        // Water has nothing planned before May, so March's R600 is all variance against zero
        MonthTableDto march = await GetMonthAsync(client, year, 3);
        MonthTableDto august = await GetMonthAsync(client, year, 8);

        MonthLineDto marchWater = march.LineTypes.Single().Lines.Single(l => l.Id == water.Id);

        marchWater.Band.ShouldBe(VarianceBand.WellWorse);
        marchWater.Text.ShouldBe("R600 over to date");
        march.Categories.Single(c => c.Id == home.Id).Band.ShouldBe(VarianceBand.WellWorse);
        august.State.ShouldBe(BudgetMonthState.Ahead);
        august.LineTypes.SelectMany(t => t.Lines).ShouldAllBe(l => l.Band == VarianceBand.NotKnown);
    }

    [Test]
    public async Task APreviewOfAProposalTheBudgetDoesNotHaveIsRefusedAndTheJsonEndpointAnswersAsBefore()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        BudgetPlanHandlers handlers = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();

        CSharpFunctionalExtensions.Result<MonthTableDto, Menlo.Lib.Budget.Errors.BudgetError> unknown =
            await handlers.GetMonthAsync(year, 3, Cancellation, [Guid.NewGuid()]);
        CSharpFunctionalExtensions.Result<MonthTableDto, Menlo.Lib.Budget.Errors.BudgetError> none =
            await handlers.GetMonthAsync(year, 3, Cancellation, []);
        MonthTableDto json = await GetMonthAsync(client, year, 3);

        unknown.IsFailure.ShouldBeTrue();
        unknown.Error.ShouldBeOfType<Menlo.Lib.Budget.Errors.ProposalNotFoundError>();
        none.IsSuccess.ShouldBeTrue();
        JsonSerializer.Serialize(none.Value, Json).ShouldBe(JsonSerializer.Serialize(json, Json));
        json.LineTypes.SelectMany(t => t.Lines).ShouldAllBe(l => l.StoredPlanned == null && l.StoredYearToDatePlanned == null && l.ProposalId == null);
        json.Categories.ShouldAllBe(c => c.StoredPlanned == null && c.StoredYearToDatePlanned == null);
        json.Net.StoredPlanned.ShouldBeNull();
    }

    [Test]
    public async Task AMonthThatIsNotAMonthOrAYearWithNoBudgetIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage thirteenth = await client.GetAsync($"/api/budgets/{year}/months/13", Cancellation);
        HttpResponseMessage noBudget = await client.GetAsync($"/api/budgets/{TestYears.Next()}/months/1", Cancellation);

        thirteenth.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        noBudget.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheMonthTableIs404WhileTheBudgetFeatureIsOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync("/api/budgets/2031/months/1", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static async Task<MonthTableDto> GetMonthAsync(HttpClient client, int year, int month)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/months/{month}", Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<MonthTableDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> CommitAsync(HttpClient client, int year, int fromMonth, params (Guid LineId, decimal Amount)[] changes) =>
        client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(fromMonth, [.. changes.Select(c => new LineAmountDto(c.LineId, c.Amount))]),
            Cancellation);

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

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
