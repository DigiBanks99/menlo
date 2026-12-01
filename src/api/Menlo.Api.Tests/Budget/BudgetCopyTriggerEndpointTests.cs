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
/// <c>GET /api/budgets/{year}/copy-checklist</c> and <c>POST /api/budgets/{year}/copy</c> with the checklist's answers
/// for triggers, against a real PostgreSQL database, with the current month pinned to May of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetCopyTriggerEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task TheChecklistListsTheTriggersEarliestMonthFirstWithTheirState()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);
        await AddTriggerAsync(client, year, "Bonus", 11);
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);
        (await client.PostAsync($"/api/budgets/{year}/triggers/{school.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/copy-checklist", Cancellation);
        CopyChecklistDto? checklist = await response.Content.ReadFromJsonAsync<CopyChecklistDto>(Json, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        checklist.ShouldNotBeNull().Triggers.Select(t => (t.Name, t.ExpectedMonth, t.State))
            .ShouldBe([("New school", 8, TriggerState.Realized), ("Bonus", 11, TriggerState.Expected)]);
    }

    [Test]
    public async Task TheChecklistForAYearWithoutABudgetAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/copy-checklist", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task ATriggerThatHappenedFoldsIntoNextYearsBaselineAndOneStillExpectedCarries()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (CategoryDto home, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);
        TriggerDto bonus = await AddTriggerAsync(client, year, "Raise", 10);
        (await AddChangeAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, null, 100m))).EnsureSuccessStatusCode();
        (await AddChangeAsync(client, year, water.Id, new ConditionalChangeRequest(bonus.Id, null, 50m))).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/copy",
            new CopyBudgetRequest([new CopyTriggerChoiceDto(school.Id, true), new CopyTriggerChoiceDto(bonus.Id, false)]),
            Cancellation);
        PlanDto nextPlan = await GetPlanAsync(client, year + 1);
        BudgetAggregate stored = await StoredAsync(factory, year + 1);
        BudgetAggregate thisYear = await StoredAsync(factory, year);

        ItShouldCreateNextYear();
        ItShouldFoldTheTriggerThatHappenedIntoTheBaseline();
        ItShouldCarryTheOtherTriggerAndItsChange();
        ItShouldLeaveThisYearAlone();

        void ItShouldCreateNextYear() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldFoldTheTriggerThatHappenedIntoTheBaseline() => nextPlan.Categories.Single().Lines.Single().Months
            .ShouldBe([1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1150m, 1150m, 1150m]);

        void ItShouldCarryTheOtherTriggerAndItsChange() => stored.ShouldSatisfyAllConditions(
            b => b.Triggers.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                t => t.Name.ShouldBe("Raise"),
                t => t.ExpectedMonth.ShouldBe(10),
                t => t.State.ShouldBe(TriggerState.Expected),
                t => t.Id.Value.ShouldNotBe(bonus.Id)),
            b => b.Lines.Single().ConditionalChanges.ShouldHaveSingleItem().TriggerId.ShouldBe(b.Triggers.Single().Id));

        void ItShouldLeaveThisYearAlone() => thisYear.ShouldSatisfyAllConditions(
            b => b.Triggers.Count.ShouldBe(2),
            b => b.Lines.Single().ConditionalChanges.Count.ShouldBe(2));
    }

    [Test]
    public async Task ACopyWithoutABodyTakesWhatTheBudgetRecords()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, LineDto water) = await SetUpHomeAsync(factory, client, year);
        (await CommitAsync(client, year, 5, water.Id, 1000m)).EnsureSuccessStatusCode();
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);
        (await AddChangeAsync(client, year, water.Id, new ConditionalChangeRequest(school.Id, 10m, null))).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/budgets/{year}/triggers/{school.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation);
        PlanDto nextPlan = await GetPlanAsync(client, year + 1);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        nextPlan.Categories.Single().Lines.Single().Months.ShouldAllBe(amount => amount == 1100m);
    }

    [Test]
    public async Task AChoiceForAMissingTriggerAnswers404AndNextYearIsNotMade()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/copy",
            new CopyBudgetRequest([new CopyTriggerChoiceDto(Guid.NewGuid(), true)]),
            Cancellation);
        HttpResponseMessage next = await client.GetAsync($"/api/budgets/{year + 1}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        next.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task CopyingWhenNextYearHasABudgetAnswers409WhateverTheChoices()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);
        TriggerDto school = await AddTriggerAsync(client, year, "New school", 8);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year + 1), Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/copy",
            new CopyBudgetRequest([new CopyTriggerChoiceDto(school.Id, true)]),
            Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    private static Task<HttpResponseMessage> AddChangeAsync(HttpClient client, int year, Guid lineId, ConditionalChangeRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/lines/{lineId}/conditional-changes", request, Cancellation);

    private static async Task<TriggerDto> AddTriggerAsync(HttpClient client, int year, string name, int month)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/triggers", new AddTriggerRequest(name, month), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TriggerDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<(CategoryDto Home, LineDto Water)> SetUpHomeAsync(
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
            displayName: "Copy Trigger Member");

        HttpResponseMessage lineResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                home.Id,
                "Water",
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        lineResponse.EnsureSuccessStatusCode();
        LineDto water = (await lineResponse.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();

        return (home, water);
    }

    private static Task<HttpResponseMessage> CommitAsync(HttpClient client, int year, int fromMonth, Guid lineId, decimal amount) =>
        client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(fromMonth, [new LineAmountDto(lineId, amount)]),
            Cancellation);

    private static async Task<PlanDto> GetPlanAsync(HttpClient client, int year)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/plan", Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlanDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<BudgetAggregate> StoredAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
    }
}
