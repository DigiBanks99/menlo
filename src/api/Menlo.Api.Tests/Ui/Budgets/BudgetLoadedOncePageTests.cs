using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Common;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The budget is a single aggregate, loaded with everything that can change with it. A request loads it at most once,
/// however many handlers it calls, against a real PostgreSQL database. A load is counted by the query that reads the
/// budget's payslips, which only a load of the whole budget reads. The current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetLoadedOncePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheBudgetPageLoadsTheBudgetOnce()
    {
        await using Household household = await HouseholdAsync();

        household.Loads.Reset();
        HttpResponseMessage response = await household.Client.GetAsync($"/budgets?year={household.Year}&edit={household.Water}&open=all", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        household.Loads.Count.ShouldBe(1);
    }

    [Test]
    public async Task HomeLoadsTheBudgetOnce()
    {
        await using Household household = await HouseholdAsync();

        household.Loads.Reset();
        HttpResponseMessage response = await household.Client.GetAsync("/", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        household.Loads.Count.ShouldBe(1);
    }

    [Test]
    public async Task SavingACategorysFormLoadsTheBudgetOnce()
    {
        await using Household household = await HouseholdAsync();

        household.Loads.Reset();
        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{household.Year}/categories/{household.Water}/commits",
            [new("fromMonth", "8"), new("lineId", household.Municipal.ToString()), new("amount", "250")]);

        response.StatusCode.ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.NoContent);
        household.Loads.Count.ShouldBe(1);
        PlanDto plan = (await household.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{household.Year}/plan", Cancellation))!;
        plan.Categories.Single(c => c.Id == household.Water).Lines.Single(l => l.Id == household.Municipal).Months[7].ShouldBe(250m);
    }

    [Test]
    public async Task TheLinePanelLoadsTheBudgetAtMostOnce()
    {
        await using Household household = await HouseholdAsync();
        string line = $"/budgets/{household.Year}/lines/{household.Sewerage}";

        household.Loads.Reset();
        HttpResponseMessage opened = await household.Client.HtmxAsync(HttpMethod.Get, $"{line}/edit");
        int opening = household.Loads.Count;

        household.Loads.Reset();
        HttpResponseMessage changed = await household.Client.HtmxAsync(
            HttpMethod.Put,
            line,
            [
                new("categoryId", household.Water.ToString()), new("name", "Sewage"), new("direction", "expense"),
                new("lineType", "fixed"), new("payerId", household.Member.Id.Value.ToString()), new("payerPercent", "100"),
                new("beneficiary", "household")
            ]);
        int changing = household.Loads.Count;

        household.Loads.Reset();
        HttpResponseMessage removed = await household.Client.HtmxAsync(HttpMethod.Delete, line);
        int removing = household.Loads.Count;

        opened.StatusCode.ShouldBe(HttpStatusCode.OK);
        changed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        opening.ShouldBeLessThanOrEqualTo(1);
        changing.ShouldBe(1);
        removing.ShouldBe(1);
    }

    [Test]
    public async Task ARefusedCategoryLoadsTheBudgetOnce()
    {
        await using Household household = await HouseholdAsync();

        household.Loads.Reset();
        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{household.Year}/categories",
            [new("name", "Water"), new("parentId", household.Home.ToString())]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        household.Loads.Count.ShouldBe(1);
    }

    [Test]
    public async Task TheNextRequestStartsFromTheDatabase()
    {
        await using Household household = await HouseholdAsync();

        household.Loads.Reset();
        (await household.Client.GetAsync($"/budgets?year={household.Year}&open=all", Cancellation)).EnsureSuccessStatusCode();
        (await household.Client.GetAsync($"/budgets?year={household.Year}&open=all", Cancellation)).EnsureSuccessStatusCode();

        household.Loads.Count.ShouldBe(2);
    }

    // A budget with Home > Water (two lines) and Home > Garden (none), on 15 July
    private async Task<Household> HouseholdAsync()
    {
        int year = TestYears.Next();
        LoadCounter loads = new();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero),
            services => services.ConfigureDbContext<MenloDbContext>(options => options.AddInterceptors(loads)));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Loaded Once Member");

        Household household = new(factory, client, year, member, loads);
        household.Home = (await household.AddCategoryAsync("Home")).Id;
        household.Water = (await household.AddCategoryAsync("Water", household.Home)).Id;
        household.Municipal = await household.AddLineAsync(household.Water, "Municipal water");
        household.Sewerage = await household.AddLineAsync(household.Water, "Sewerage");
        return household;
    }

    // Counts the queries that read a budget's payslips: one for each time a whole budget is loaded
    private sealed class LoadCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => _count;

        public void Reset() => Interlocked.Exchange(ref _count, 0);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("budget.payslips", StringComparison.Ordinal)
                && command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref _count);
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class Household(PostgresTestWebApplicationFactory factory, HttpClient client, int year, User member, LoadCounter loads) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public User Member => member;

        public LoadCounter Loads => loads;

        public Guid Home { get; set; }

        public Guid Water { get; set; }

        public Guid Municipal { get; set; }

        public Guid Sewerage { get; set; }

        public async Task<CategoryDto> AddCategoryAsync(string name, Guid? parentId = null)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name, parentId), Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
        }

        public async Task<Guid> AddLineAsync(Guid categoryId, string name)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(categoryId, name, LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
