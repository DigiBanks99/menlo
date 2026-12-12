using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Ui;
using Menlo.Application.Common;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// A change that loses a race with someone else's change to the same budget, against a real PostgreSQL database and
/// the whole pipeline. The race is made to happen on purpose: just before the save, another connection writes the
/// budget's row, which moves its version.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetConflictEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheJsonApiAnswersAChangeThatLostTheRace()
    {
        (HttpClient client, int year, RivalWrite rival) = await BudgetAsync();

        rival.Arm();
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new { name = "Home" }, Cancellation);
        string body = await response.Content.ReadAsStringAsync(Cancellation);
        rival.Disarm();
        string[] saved = await CategoryNamesAsync(client, year);

        ItShouldAnswerConflict();
        ItShouldSayWhy();
        ItShouldSaveNothing();

        void ItShouldAnswerConflict() => response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        void ItShouldSayWhy() => body.ShouldContain("Budget.Changed");

        void ItShouldSaveNothing() => saved.ShouldBeEmpty();
    }

    [Test]
    public async Task AFormOnTheBudgetPageAnswersAChangeThatLostTheRace()
    {
        (HttpClient client, int year, RivalWrite rival) = await BudgetAsync();

        rival.Arm();
        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/categories", [new("name", "Home")]);
        rival.Disarm();
        string trigger = response.Headers.TryGetValues("HX-Trigger", out IEnumerable<string>? values) ? string.Join(' ', values) : string.Empty;
        string[] saved = await CategoryNamesAsync(client, year);

        ItShouldSwapNothing();
        ItShouldToastWhatHappened();
        ItShouldReloadTheBudget();
        ItShouldSaveNothing();

        void ItShouldSwapNothing() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldToastWhatHappened() => trigger.ShouldContain("Someone else changed the budget");

        void ItShouldReloadTheBudget() => trigger.ShouldContain("budget-changed");

        void ItShouldSaveNothing() => saved.ShouldBeEmpty();
    }

    [Test]
    public async Task NotHappenedOnTheTriggersPageAnswersAChangeThatLostTheRace()
    {
        (HttpClient client, int year, RivalWrite rival) = await BudgetAsync();
        HttpResponseMessage added = await client.PostAsJsonAsync($"/api/budgets/{year}/triggers", new { name = "New school", expectedMonth = 9 }, Cancellation);
        Guid triggerId = (await added.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(Cancellation)).GetProperty("id").GetGuid();
        (await client.PostAsync($"/api/budgets/{year}/triggers/{triggerId}/realize", null, Cancellation)).EnsureSuccessStatusCode();

        rival.Arm();
        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/triggers/{triggerId}/not-happened");
        rival.Disarm();
        string trigger = response.Headers.TryGetValues("HX-Trigger", out IEnumerable<string>? values) ? string.Join(' ', values) : string.Empty;
        using HttpResponseMessage listed = await client.GetAsync($"/api/budgets/{year}/triggers", Cancellation);
        string state = (await listed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(Cancellation))[0].GetProperty("state").ToString();

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        trigger.ShouldContain("Someone else changed the budget");
        trigger.ShouldContain("budget-changed");
        state.ShouldBeOneOf("Realized", "1");
    }

    [Test]
    public async Task ASaveThatNobodyRacesSucceeds()
    {
        (HttpClient client, int year, RivalWrite _) = await BudgetAsync();

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new { name = "Home" }, Cancellation);
        string[] saved = await CategoryNamesAsync(client, year);

        ItShouldBeCreated();
        ItShouldSaveTheCategory();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldSaveTheCategory() => saved.ShouldBe(["Home"]);
    }

    private async Task<(HttpClient Client, int Year, RivalWrite Rival)> BudgetAsync()
    {
        int year = TestYears.Next();
        RivalWrite rival = new(fixture.ConnectionString, year);
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            BudgetOn,
            new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero),
            services => services.ConfigureDbContext<MenloDbContext>(options => options.AddInterceptors(rival)));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new { year }, Cancellation)).EnsureSuccessStatusCode();
        return (client, year, rival);
    }

    private static async Task<string[]> CategoryNamesAsync(HttpClient client, int year)
    {
        using HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}", Cancellation);
        response.EnsureSuccessStatusCode();
        using System.Text.Json.JsonDocument budget = await System.Text.Json.JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(Cancellation),
            cancellationToken: Cancellation);
        return [.. budget.RootElement.GetProperty("categories").EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];
    }

    // Writes the budget's row from another connection, once, just before a save, so the save finds the budget changed
    private sealed class RivalWrite(string connectionString, int year) : SaveChangesInterceptor
    {
        private int _armed;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public void Disarm() => Interlocked.Exchange(ref _armed, 0);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                await using NpgsqlConnection connection = new(connectionString);
                await connection.OpenAsync(cancellationToken);
                await using NpgsqlCommand command = new("UPDATE budget.budgets SET year = year WHERE year = @year", connection);
                command.Parameters.AddWithValue("year", year);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
