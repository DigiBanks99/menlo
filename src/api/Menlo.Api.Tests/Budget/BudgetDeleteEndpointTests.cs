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
/// <c>DELETE /api/budgets/{year}</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetDeleteEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset JanuaryOf(int year) => new(year, 1, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberDeletesABudgetWithEverythingOnIt()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        User member = await NewMemberAsync(factory);
        (Guid tagId, Guid unitId) = await SetUpFullBudgetAsync(client, year, member);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}", Cancellation);
        HttpResponseMessage fetched = await client.GetAsync($"/api/budgets/{year}", Cancellation);
        HttpResponseMessage again = await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation);
        BudgetDto? recreated = await again.Content.ReadFromJsonAsync<BudgetDto>(Json, Cancellation);
        (int tags, int rentalUnits) = await HouseholdRecordsAsync(factory, tagId, unitId);

        ItShouldAnswerNoContent();
        ItShouldAnswerNotFoundForTheYearAfter();
        ItShouldAllowTheYearToBeCreatedAgainEmpty();
        ItShouldKeepTheBeneficiaryTagAndRentalUnit();

        void ItShouldAnswerNoContent() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldAnswerNotFoundForTheYearAfter() => fetched.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldAllowTheYearToBeCreatedAgainEmpty() => recreated.ShouldNotBeNull().Categories.ShouldBeEmpty();

        void ItShouldKeepTheBeneficiaryTagAndRentalUnit() => (tags, rentalUnits).ShouldBe((1, 1));
    }

    [Test]
    public async Task DeletingAYearWithNoBudgetIsRefusedWith404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);

        response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound"));
    }

    [Test]
    public async Task DeletingABudgetWithAPaymentIsRefusedWith409()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        User member = await NewMemberAsync(factory);
        (_, LineDto water) = await SetUpHomeAsync(client, year, member);
        await RecordPaymentAsync(factory, year, water.Id, member);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);
        HttpResponseMessage fetched = await client.GetAsync($"/api/budgets/{year}", Cancellation);

        ItShouldRefuseWithTheReason();
        ItShouldKeepTheBudget();

        void ItShouldRefuseWithTheReason() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.HasPayments"));

        void ItShouldKeepTheBudget() => fetched.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task DeletingABudgetWhoseYearHasStartedIsRefusedWith422()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            BudgetOn, new DateTimeOffset(year, 2, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}", Cancellation);
        using JsonDocument problem = await ReadProblemAsync(response);
        HttpResponseMessage fetched = await client.GetAsync($"/api/budgets/{year}", Cancellation);

        ItShouldRefuseWithTheReason();
        ItShouldKeepTheBudget();

        void ItShouldRefuseWithTheReason() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.YearStarted"));

        void ItShouldKeepTheBudget() => fetched.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task ALineCopiedIntoNextYearSurvivesTheDeletionOfTheLineItCameFrom()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, JanuaryOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        User member = await NewMemberAsync(factory);
        (_, LineDto water) = await SetUpHomeAsync(client, year, member);
        (await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation)).EnsureSuccessStatusCode();
        Line before = await StoredCopyAsync(factory, year + 1);

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}", Cancellation);
        Line after = await StoredCopyAsync(factory, year + 1);

        ItShouldHaveBeenCopiedFromTheLine();
        ItShouldDeleteTheBudget();
        ItShouldKeepTheCopiedLine();
        ItShouldForgetWhereItCameFrom();

        void ItShouldHaveBeenCopiedFromTheLine() => before.CopiedFromLineId.ShouldBe(new LineId(water.Id));

        void ItShouldDeleteTheBudget() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldKeepTheCopiedLine() => after.Id.ShouldBe(before.Id);

        void ItShouldForgetWhereItCameFrom() => after.CopiedFromLineId.ShouldBeNull();
    }

    private static async Task<Line> StoredCopyAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
        return budget.Lines.Single();
    }

    private static async Task<(int Tags, int RentalUnits)> HouseholdRecordsAsync(PostgresTestWebApplicationFactory factory, Guid tagId, Guid unitId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        int tags = await context.BeneficiaryTags.CountAsync(t => t.Id == new BeneficiaryTagId(tagId), Cancellation);
        int rentalUnits = await context.RentalUnits.CountAsync(u => u.Id == new RentalUnitId(unitId), Cancellation);
        return (tags, rentalUnits);
    }

    private static async Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory) =>
        await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Delete Member");

    private static async Task<(CategoryDto Home, LineDto Water)> SetUpHomeAsync(HttpClient client, int year, User member)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto home = await PostAsync<CategoryDto>(client, $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"));
        LineDto water = await PostAsync<LineDto>(
            client,
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                home.Id,
                "Water",
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)));
        return (home, water);
    }

    // A budget with a subcategory and its line, a line for a tag and a rental unit, a payslip and a trigger
    private static async Task<(Guid TagId, Guid UnitId)> SetUpFullBudgetAsync(HttpClient client, int year, User member)
    {
        (CategoryDto home, LineDto water) = await SetUpHomeAsync(client, year, member);
        CategoryDto electricity = await PostAsync<CategoryDto>(client, $"/api/budgets/{year}/categories", new AddCategoryRequest("Utilities"));
        CategoryDto sub = await PostAsync<CategoryDto>(client, $"/api/budgets/{year}/categories", new AddCategoryRequest("Power", electricity.Id));
        BeneficiaryTagDto tag = await PostAsync<BeneficiaryTagDto>(client, "/api/beneficiary-tags", new BeneficiaryTagRequest($"Child {Guid.NewGuid():N}"));
        RentalUnitDto unit = await PostAsync<RentalUnitDto>(client, "/api/rental-units", new CreateRentalUnitRequest($"Cottage {Guid.NewGuid():N}"));
        await PostAsync<LineDto>(
            client,
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                sub.Id,
                "Power",
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(TagId: tag.Id)));
        await PostAsync<LineDto>(
            client,
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                home.Id,
                "Rent",
                LineDirection.Income,
                LineType.Fixed,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true),
                RentalUnitId: unit.Id));
        await PostAsync<PayslipDto>(client, $"/api/budgets/{year}/payslips", new CreatePayslipRequest(member.Id.Value, "Main job"));
        await PostAsync<TriggerDto>(client, $"/api/budgets/{year}/triggers", new AddTriggerRequest("New job", 6));
        ProposalDto proposal = await PostAsync<ProposalDto>(client, $"/api/budgets/{year}/proposals", new CreateProposalRequest("Cheaper water"));
        await PostAsync<ProposalChangeDto>(
            client, $"/api/budgets/{year}/proposals/{proposal.Id}/changes", new StageProposalChangeRequest(ProposalChangeKind.DatedChange, water.Id, 3, 90m));
        await PostAsync<ProposalChangeDto>(
            client,
            $"/api/budgets/{year}/proposals/{proposal.Id}/changes",
            new StageProposalChangeRequest(
                ProposalChangeKind.NewLine,
                Line: new AddLineRequest(
                    home.Id, "Gardener", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true))));
        return (tag.Id, unit.Id);
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string url, object body) where T : class
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(url, body, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task RecordPaymentAsync(PostgresTestWebApplicationFactory factory, int year, Guid lineId, User member)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        Money amount = Money.Create(120m, "ZAR").Value;
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(year, 3, 14),
            amount,
            member.Id,
            null,
            [new NewPaymentSplit(new LineId(lineId), null, amount)])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
}
