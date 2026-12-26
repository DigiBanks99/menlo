using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Common;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The Triggers section's "Carried as happened" list on next year's page, and the button that puts an entry back, against a
/// real PostgreSQL database. The clock is on 15 July of the year the budget was copied from.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetFoldedTriggerPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset July(int year) => new(year, 7, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task TheListShowsEachFoldedTriggerWithItsNameAndMonth()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, July(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        await CopyWithHappenedAsync(client, year, ("New school", 10), ("Bonus", 8));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year + 1}&panel=triggers&open=all", Cancellation)).DocumentAsync();
        IElement[] rows = [.. page.ByTestId("budget-folded-triggers-list").QuerySelectorAll("[data-testid='budget-trigger']")];

        page.ByTestId("budget-folded-triggers").TextContent.ShouldContain("Carried as happened");
        rows.Select(r => r.ByTestId("budget-trigger-name").TextContent.Trim()).ShouldBe(["Bonus", "New school"]);
        rows.Select(r => r.ByTestId("budget-trigger-month").TextContent.Trim()).ShouldBe([$"August {year + 1}", $"October {year + 1}"]);
        rows.ShouldAllBe(r => r.FindByTestId("budget-trigger-not-happened") != null);
        rows.ShouldAllBe(r => r.FindByTestId("budget-trigger-remove") == null);
        page.ByTestId("budget-triggers-empty").ShouldNotBeNull();
    }

    [Test]
    public async Task TheListIsAbsentWhenTheBudgetFoldedNothing()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, July(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        await CopyWithHappenedAsync(client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year + 1}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        page.ByTestId("budget-triggers").ShouldNotBeNull();
        page.FindByTestId("budget-folded-triggers").ShouldBeNull();
    }

    [Test]
    public async Task PressingNotHappenedMovesTheEntryIntoTheTriggersListAsExpected()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, July(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        await CopyWithHappenedAsync(client, year, ("New school", 10));
        string url = await FoldedUrlAsync(client, year + 1);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, url);
        using JsonDocument events = JsonDocument.Parse(response.Triggers());
        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year + 1}&panel=triggers&open=all", Cancellation)).DocumentAsync();
        IElement row = page.ByTestId("budget-triggers-list").ByTestId("budget-trigger");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        events.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("New school is expected again.");
        events.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        page.FindByTestId("budget-folded-triggers").ShouldBeNull();
        row.ByTestId("budget-trigger-name").TextContent.Trim().ShouldBe("New school");
        row.ByTestId("budget-trigger-state").TextContent.Trim().ShouldBe("Expected");
        row.ByTestId("budget-trigger-month").TextContent.Trim().ShouldBe($"October {year + 1}");
    }

    [Test]
    public async Task AnEntryCanStillBePutBackAfterTheYearBeforesTriggerIsRemoved()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, July(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        await CopyWithHappenedAsync(client, year, ("New school", 10));
        IHtmlDocument before = await (await client.GetAsync($"/budgets?year={year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        HttpResponseMessage removed = await client.HtmxAsync(
            HttpMethod.Delete, before.ByTestId("budget-trigger-remove").GetAttribute("hx-delete")!);
        HttpResponseMessage putBack = await client.HtmxAsync(HttpMethod.Post, await FoldedUrlAsync(client, year + 1));

        removed.Triggers().ShouldContain("Removed New school.");
        putBack.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        putBack.Triggers().ShouldContain("New school is expected again.");
    }

    [Test]
    public async Task AnEntryThatHasGoneAnswers404()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, July(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        await CopyWithHappenedAsync(client, year, ("New school", 10));
        string url = await FoldedUrlAsync(client, year + 1);

        HttpResponseMessage unknownEntry = await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year + 1}/triggers/folded/{Guid.NewGuid()}/not-happened");
        HttpResponseMessage unknownYear = await client.HtmxAsync(HttpMethod.Post, url.Replace($"/{year + 1}/", $"/{TestYears.Next()}/"));
        HttpResponseMessage again = await client.HtmxAsync(HttpMethod.Post, url);
        HttpResponseMessage twice = await client.HtmxAsync(HttpMethod.Post, url);

        again.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        foreach (HttpResponseMessage response in new[] { unknownEntry, unknownYear, twice })
        {
            using JsonDocument events = JsonDocument.Parse(response.Triggers());
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            events.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
            events.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }
    }

    [Test]
    public async Task AStaleBudgetRefusesWithBudgetChangedAndKeepsTheEntry()
    {
        int year = TestYears.NextWithTheYearAfter();
        BudgetCopyTriggerEndpointTests.RivalWrite rival = new(fixture.ConnectionString, year + 1);
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            BudgetOn,
            July(year),
            services => services.ConfigureDbContext<MenloDbContext>(options => options.AddInterceptors(rival)));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        await CopyWithHappenedAsync(client, year, ("New school", 10));
        string url = await FoldedUrlAsync(client, year + 1);

        rival.Arm();
        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, url);
        rival.Disarm();
        using JsonDocument events = JsonDocument.Parse(response.Triggers());
        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year + 1}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        events.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldContain("Someone else changed the budget");
        events.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        page.ByTestId("budget-folded-triggers-list").ByTestId("budget-trigger-name").TextContent.Trim().ShouldBe("New school");
    }

    // Copies the year to the next after the given triggers, in the given months, have happened
    private static async Task CopyWithHappenedAsync(HttpClient client, int year, params (string Name, int Month)[] happened)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        foreach ((string name, int month) in happened)
        {
            HttpResponseMessage added = await client.PostAsJsonAsync($"/api/budgets/{year}/triggers", new AddTriggerRequest(name, month), Cancellation);
            added.EnsureSuccessStatusCode();
            TriggerDto trigger = (await added.Content.ReadFromJsonAsync<TriggerDto>(Cancellation))!;
            (await client.PostAsync($"/api/budgets/{year}/triggers/{trigger.Id}/realize", null, Cancellation)).EnsureSuccessStatusCode();
        }

        (await client.PostAsync($"/api/budgets/{year}/copy", content: null, Cancellation)).EnsureSuccessStatusCode();
    }

    private static async Task<string> FoldedUrlAsync(HttpClient client, int year)
    {
        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&panel=triggers&open=all", Cancellation)).DocumentAsync();

        return page.ByTestId("budget-folded-triggers-list").ByTestId("budget-trigger-not-happened").GetAttribute("hx-post")!;
    }
}
