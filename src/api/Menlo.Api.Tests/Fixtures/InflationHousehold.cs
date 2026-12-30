using Menlo.Api.Budget;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Tests.Ui;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// A budget for the tests of lines that follow inflation, with the clock in January of its year: groceries at R 6 000 a
/// month, a car service of R 4 000 in March and R 2 500 in September, and an insurance of R 1 200 a month that rises 6%
/// every July. Tests that use it run one at a time, because the global variables are shared: mark them
/// <c>[NotInParallel(GlobalVariablesInTests.Key)]</c>.
/// </summary>
internal sealed class InflationHousehold(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    public HttpClient Client => client;

    public IServiceProvider Services => factory.Services;

    public int Year => year;

    public CategoryDto Food { get; private set; } = null!;

    public Guid Groceries { get; private set; }

    public Guid Service { get; private set; }

    public Guid Insurance { get; private set; }

    /// <summary>Makes the budget.</summary>
    /// <param name="fixture">The database.</param>
    /// <param name="inflation">The inflation from January of its year, or null for no figure.</param>
    /// <param name="years">How many years in a row the test needs: two or three.</param>
    public static async Task<InflationHousehold> StartAsync(PostgresApiFixture fixture, decimal? inflation, int years = 2)
    {
        int year = years == 3 ? TestYears.NextWithTheYearsAround() - 1 : TestYears.NextWithTheYearAfter();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }, Cancellation);
        InflationHousehold household = new(factory, client, year);
        await FillAsync(household);
        await GlobalVariablesInTests.ClearAsync(factory.Services);
        if (inflation is { } percent)
        {
            await GlobalVariablesInTests.AddInflationAsync(factory.Services, percent, new DateOnly(year, 1, 1));
        }

        return household;
    }

    private static async Task FillAsync(InflationHousehold household)
    {
        HttpClient client = household.Client;
        string budget = $"/api/budgets/{household.Year}";
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(household.Year), Cancellation)).EnsureSuccessStatusCode();
        household.Food = await AddCategoryAsync("Food");
        CategoryDto car = await AddCategoryAsync("Car");
        household.Groceries = (await household.AddLineAsync(household.Food, "Groceries", LineType.Variable)).Id;
        household.Insurance = (await household.AddLineAsync(car, "Insurance", LineType.Fixed)).Id;
        household.Service = (await household.AddLineAsync(car, "Car service", LineType.Event)).Id;
        (await client.PostAsJsonAsync(
            $"{budget}/commits",
            new CommitRequest(1, [new LineAmountDto(household.Groceries, 6000m), new LineAmountDto(household.Insurance, 1200m)]),
            Cancellation)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"{budget}/lines/{household.Insurance}/yearly-changes", new YearlyChangeRequest(7, 6m, null), Cancellation))
            .EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"{budget}/lines/{household.Service}/event-amounts/3", new EventAmountRequest(4000m), Cancellation)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"{budget}/lines/{household.Service}/event-amounts/9", new EventAmountRequest(2500m), Cancellation)).EnsureSuccessStatusCode();

        async Task<CategoryDto> AddCategoryAsync(string name)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"{budget}/categories", new AddCategoryRequest(name), Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
        }
    }

    public async Task<LineDto> AddLineAsync(CategoryDto category, string name, LineType type)
    {
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Inflation Member");
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(category.Id, name, LineDirection.Expense, type, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!;
    }

    /// <summary>Ticks "Follows inflation" in the line's Adjust panel.</summary>
    public async Task FollowAsync(Guid line) =>
        (await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/lines/{line}/adjust/inflation", [new("follows", "true")])).EnsureSuccessStatusCode();

    /// <summary>Copies the year, with the lines that follow, or with each line's own choice when none are given.</summary>
    public Task<HttpResponseMessage> CopyAsync(params Guid[] lines) => client.PostAsJsonAsync(
        $"/api/budgets/{year}/copy",
        new CopyBudgetRequest(null, InflationLines: lines.Length == 0 ? null : lines),
        Cancellation);

    public async Task<CopyChecklistDto> ChecklistAsync(int? of = null) =>
        (await client.GetFromJsonAsync<CopyChecklistDto>($"/api/budgets/{of ?? year}/copy-checklist", Cancellation))!;

    public async Task<PlanLineDto> LineAsync(int of, string name) =>
        (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{of}/plan", Cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == name);

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await factory.DisposeAsync();
    }
}
