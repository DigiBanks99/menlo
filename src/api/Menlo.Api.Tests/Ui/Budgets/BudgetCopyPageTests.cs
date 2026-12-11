using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The year copy checklist page and its confirmation, against a real PostgreSQL database, with the clock in January of
/// the year copied.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetCopyPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // A year no test makes a budget for
    private const int NoBudgetYear = 1;

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheYearToolsSectionOffersToCopyToNextYear()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=year&open=all", Cancellation)).DocumentAsync();
        IElement link = page.ByTestId("budget-rail-panel").ByTestId("budget-copy-link");

        link.GetAttribute("href").ShouldBe($"/budgets/{setup.Year}/copy");
        link.TextContent.Trim().ShouldBe($"Copy to {setup.Year + 1}");
    }

    [Test]
    public async Task TheChecklistListsTheTriggersEventLinesAndLinesPlannedAtZero()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto job = await setup.AddTriggerAsync("New job", 3);
        await setup.AddEventLineAsync("Car service");

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets/{setup.Year}/copy", Cancellation)).DocumentAsync();

        page.ByTestId("budget-copy-title").TextContent.Trim().ShouldBe($"Copy {setup.Year} to {setup.Year + 1}");
        IElement trigger = page.ByTestId("budget-copy-trigger");
        trigger.GetAttribute("value").ShouldBe(job.Id.ToString());
        trigger.HasAttribute("checked").ShouldBeFalse();
        IElement eventLine = page.ByTestId("budget-copy-event");
        eventLine.GetAttribute("name").ShouldBe("keep");
        eventLine.HasAttribute("checked").ShouldBeTrue();
        page.ByTestId("budget-copy-zero-line").TextContent.ShouldContain("Water");
        page.ByTestId("budget-copy-summary").TextContent.ShouldContain("Overrides and actuals stay behind.");
        page.ByTestId("budget-copy-confirm").TextContent.Trim().ShouldBe($"Copy to {setup.Year + 1}");
    }

    [Test]
    public async Task ConfirmingCopiesTheYearAndOpensNextYear()
    {
        await using Setup setup = await SetupAsync();
        TriggerDto job = await setup.AddTriggerAsync("New job", 3);
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets/{setup.Year}/copy", Cancellation)).DocumentAsync();
        string trigger = page.ByTestId("budget-copy-trigger").GetAttribute("value")!;

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setup.Year}/copy",
            [new("realized", trigger), new("dismissZero", "true")]);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues("HX-Location").Single().ShouldContain($"/budgets?year={setup.Year + 1}");
        BudgetDto next = (await setup.Client.GetFromJsonAsync<BudgetDto>($"/api/budgets/{setup.Year + 1}", Json, Cancellation))!;
        next.Year.ShouldBe(setup.Year + 1);
        job.Id.ToString().ShouldBe(trigger);
        PlanDto plan = (await setup.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{setup.Year + 1}/plan", Json, Cancellation))!;
        plan.Categories.SelectMany(c => c.Lines).ShouldBeEmpty();
    }

    [Test]
    public async Task ADismissedEventLineIsLeftOutOfNextYear()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddEventLineAsync("Car service");

        // Nothing under "keep": the event line is dismissed
        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/copy", []);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        PlanDto plan = (await setup.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{setup.Year + 1}/plan", Json, Cancellation))!;
        plan.Categories.SelectMany(c => c.Lines).Select(l => l.Name).ShouldBe(["Water"]);
    }

    [Test]
    public async Task ACopyIntoAYearThatHasABudgetIsRefused()
    {
        await using Setup setup = await SetupAsync();
        (await setup.Client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(setup.Year + 1), Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets/{setup.Year}/copy", Cancellation)).DocumentAsync();
        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/copy", []);

        page.ByTestId("budget-copy-taken").TextContent.ShouldContain("already has a budget");
        page.FindByTestId("budget-copy-confirm").ShouldBeNull();
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues("HX-Trigger").Single().ShouldContain("error");
    }

    [Test]
    public async Task AYearWithoutABudgetHasNoChecklist()
    {
        await using Setup setup = await SetupAsync();

        (await setup.Client.GetAsync($"/budgets/{NoBudgetYear}/copy", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{NoBudgetYear}/copy", [])).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheChecklistIsNotFoundWhileTheBudgetIsOff()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);

        (await client.GetAsync($"/budgets/{year}/copy", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.NextWithTheYearAfter();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 10, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto home = (await (await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation))
            .Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation))!;
        Setup setup = new(factory, client, year, home);
        await setup.AddLineAsync("Water", LineType.Fixed);

        return setup;
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year, CategoryDto home) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Task AddEventLineAsync(string name) => AddLineAsync(name, LineType.Event);

        public async Task AddLineAsync(string name, LineType lineType)
        {
            User member = await UserApiTestData.ProvisionUserAsync(
                factory.Services,
                externalId: $"external-{Guid.NewGuid():N}",
                email: $"member-{Guid.NewGuid():N}@menlo.app",
                displayName: "Budget Copy Member");
            (await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(home.Id, name, LineDirection.Expense, lineType, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                Cancellation)).EnsureSuccessStatusCode();
        }

        public async Task<TriggerDto> AddTriggerAsync(string name, int month)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/triggers", new AddTriggerRequest(name, month), Cancellation);
            response.EnsureSuccessStatusCode();

            return (await response.Content.ReadFromJsonAsync<TriggerDto>(Cancellation))!;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
