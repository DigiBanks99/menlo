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
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// A run's follow suggestions, against a real PostgreSQL database: the rules pass over a year's payments, a dated change
/// staged into each suggestion, and what a second run does. A run calls <c>BudgetProposalHandlers.FollowAsync</c>,
/// which has no endpoint, so these tests call it.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetFollowEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ARunFollowsALineThatIsPaidMoreThanPlannedAndShowsTheChangeInThePreview()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);

        Result<IReadOnlyList<SuggestionResultDto>, BudgetError> run = await FollowAsync(may, year);
        IReadOnlyList<ProposalDto> listed = (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year}/proposals", Json, Cancellation)).ShouldNotBeNull();

        run.Value.ShouldHaveSingleItem().Outcome.ShouldBe(SuggestionOutcome.Created);
        ProposalDto suggestion = listed.ShouldHaveSingleItem();
        suggestion.ShouldSatisfyAllConditions(
            p => p.Name.ShouldBe("Follow Food at R3 000"),
            p => p.Suggestion!.Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend),
            p => p.Suggestion!.WorkedOn.ShouldBeFalse());
        ProposalChangeDto change = suggestion.Changes.ShouldHaveSingleItem();
        change.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.DatedChange),
            c => c.Month.ShouldBe(5),
            c => c.Amount.ShouldBe(3000m));
    }

    [Test]
    public async Task ASecondRunChangesNothingAndTheStoredPlanIsNotTouched()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);
        await FollowAsync(may, year);

        Result<IReadOnlyList<SuggestionResultDto>, BudgetError> second = await FollowAsync(may, year);
        BudgetAggregate stored = await StoredAsync(may, year);

        second.Value.ShouldHaveSingleItem().Outcome.ShouldBe(SuggestionOutcome.Unchanged);
        stored.Proposals.ShouldHaveSingleItem().Changes.ShouldHaveSingleItem();
        stored.Lines.Single().PlannedAmounts.Single(p => p.Month == 5).Amount.Amount.ShouldBe(2500m);
    }

    [Test]
    public async Task ARunWithNothingOffPlanMakesNoSuggestion()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        await PayAsync(may, year, food.Id, member, 2, 2500m, 3, 2500m, 4, 2500m);

        Result<IReadOnlyList<SuggestionResultDto>, BudgetError> run = await FollowAsync(may, year);

        run.Value.ShouldBeEmpty();
        (await StoredAsync(may, year)).Proposals.ShouldBeEmpty();
    }

    [Test]
    public async Task ARunNeverFollowsAnIncomeLineEvenWhenItIsPaidOffPlan()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory january = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await january.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        HttpResponseMessage added = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(food.CategoryId, "Rent received", LineDirection.Income, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        added.EnsureSuccessStatusCode();
        LineDto rent = (await added.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits", new CommitRequest(1, [new LineAmountDto(rent.Id, 10000m)]), Cancellation)).EnsureSuccessStatusCode();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        await PayAsync(may, year, rent.Id, member, PaymentKind.IncomePayment, 2, 8000m, 3, 8000m, 4, 8000m);

        Result<IReadOnlyList<SuggestionResultDto>, BudgetError> run = await FollowAsync(may, year);

        run.IsSuccess.ShouldBeTrue();
        run.Value.ShouldBeEmpty();
        (await StoredAsync(may, year)).Proposals.ShouldBeEmpty();
    }

    [Test]
    public async Task ARunInAPastYearHasNoOpenMonthSoItMakesNothing()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory later = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year + 1, 2, 10, 10, 0, 0, TimeSpan.Zero));
        await PayAsync(later, year, food.Id, member, 9, 3000m, 10, 3000m, 11, 3000m);

        Result<IReadOnlyList<SuggestionResultDto>, BudgetError> run = await FollowAsync(later, year);

        run.Value.ShouldBeEmpty();
        (await StoredAsync(later, year)).Proposals.ShouldBeEmpty();
    }

    [Test]
    public async Task ARunInTheYearBeforeItHasBegunMakesNothing()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory earlier = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year - 1, 11, 10, 10, 0, 0, TimeSpan.Zero));
        await PayAsync(earlier, year, food.Id, member, 1, 3000m);

        (await FollowAsync(earlier, year)).Value.ShouldBeEmpty();
    }

    [Test]
    public async Task ARunDoesNotReplaceASuggestionAMemberRenamed()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);
        SuggestionResultDto made = (await FollowAsync(may, year)).Value.Single();
        (await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/proposals/{made.Proposal!.Id}", new RenameProposalRequest("Mine"), Cancellation)).EnsureSuccessStatusCode();
        await PayAsync(may, year, food.Id, member, 1, 6000m);

        SuggestionResultDto second = (await FollowAsync(may, year)).Value.Single();

        second.Outcome.ShouldBe(SuggestionOutcome.LeftAlone);
        (await StoredAsync(may, year)).Proposals.ShouldHaveSingleItem().Name.ShouldBe("Mine");
    }

    [Test]
    public async Task ARunDismissesASuggestionWhenTheLineHasRecoveredAndTheCountGoesDown()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);
        await FollowAsync(may, year);
        (await OpenSuggestionsAsync(may, year)).ShouldBe(1);
        await ClearPaymentsAsync(may, year);

        await FollowAsync(may, year);
        BudgetAggregate stored = await StoredAsync(may, year);

        stored.Proposals.ShouldBeEmpty();
        stored.DismissedSuggestions.ShouldHaveSingleItem().Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend);
        (await OpenSuggestionsAsync(may, year)).ShouldBe(0);
    }

    [Test]
    public async Task ARunKeepsASuggestionAMemberRenamedEvenWhenTheLineHasRecovered()
    {
        int year = TestYears.Next();
        (LineDto food, User member) = await SetUpAsync(year);
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await may.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await PayAsync(may, year, food.Id, member, 2, 3000m, 3, 3000m, 4, 3000m);
        SuggestionResultDto made = (await FollowAsync(may, year)).Value.Single();
        (await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/proposals/{made.Proposal!.Id}", new RenameProposalRequest("Mine"), Cancellation)).EnsureSuccessStatusCode();
        await ClearPaymentsAsync(may, year);

        await FollowAsync(may, year);

        (await StoredAsync(may, year)).Proposals.ShouldHaveSingleItem().Name.ShouldBe("Mine");
    }

    [Test]
    public async Task AYearWithNoBudgetIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory may = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero));

        (await FollowAsync(may, year)).Error.ShouldBeOfType<BudgetNotFoundError>();
    }

    private static async Task<Result<IReadOnlyList<SuggestionResultDto>, BudgetError>> FollowAsync(
        PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>().FollowAsync(year, Cancellation);
    }

    // The payments that made the line run over, taken away: the line has recovered
    private static async Task ClearPaymentsAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        context.Payments.RemoveRange(await context.Payments.Where(p => p.BudgetId == budget.Id).ToListAsync(Cancellation));
        await context.SaveChangesAsync(Cancellation);
    }

    private static async Task<int> OpenSuggestionsAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<BudgetAgentHandlers>().OpenSuggestionsAsync(year, Cancellation);
    }

    private static async Task<BudgetAggregate> StoredAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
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
