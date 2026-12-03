using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The side rail's Proposals section: listing a year's proposals, creating one, renaming it and dropping it, against a
/// real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetProposalPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset At(int year, int month) => new(year, month, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task TheSectionListsTheProposalsByName()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("Zoo trip");
        await setup.AddAsync("New school");

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=proposals", Cancellation)).DocumentAsync();
        IElement[] rows = [.. page.ByTestId("budget-proposals-list").QuerySelectorAll("[data-testid='budget-proposal']")];

        page.ByTestId("budget-rail-proposals").GetAttribute("aria-expanded").ShouldBe("true");
        rows.Select(r => r.ByTestId("budget-proposal-name").TextContent.Trim()).ShouldBe(["New school", "Zoo trip"]);
        rows.Select(r => r.ByTestId("budget-proposal-changes").TextContent.Trim()).ShouldBe(["No changes yet", "No changes yet"]);
        page.FindByTestId("budget-proposals-empty").ShouldBeNull();
    }

    [Test]
    public async Task EachRowHasRenameAndDropButtons()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto proposal = await setup.AddAsync("New school");

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=proposals", Cancellation)).DocumentAsync();
        IElement row = page.ByTestId("budget-proposal");
        IElement edit = row.ByTestId("budget-proposal-edit");
        IElement drop = row.ByTestId("budget-proposal-drop");

        edit.GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/proposals/{proposal.Id}/edit");
        edit.GetAttribute("aria-label").ShouldBe("Rename New school");
        edit.GetAttribute("hx-target").ShouldBe("closest li");
        drop.GetAttribute("hx-delete").ShouldBe($"/budgets/{setup.Year}/proposals/{proposal.Id}");
        drop.GetAttribute("aria-label").ShouldBe("Drop New school");
        drop.GetAttribute("hx-confirm")!.ShouldContain("New school");
    }

    [Test]
    public async Task AYearWithNoProposalsSaysSoAndStillOffersTheForm()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=proposals", Cancellation)).DocumentAsync();

        page.ByTestId("budget-proposals-empty").TextContent.ShouldContain("No proposals yet");
        page.FindByTestId("budget-proposals-list").ShouldBeNull();
        page.FindByTestId("budget-proposal").ShouldBeNull();
        page.ByTestId("budget-proposal-name-input").ShouldNotBeNull();
        page.ByTestId("budget-proposal-add").ShouldNotBeNull();
    }

    [Test]
    public async Task TheProposalsAreNotListedWhileTheSectionIsClosedOrAnotherIsOpen()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddAsync("New school");

        IHtmlDocument closed = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}", Cancellation)).DocumentAsync();
        IHtmlDocument other = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=key", Cancellation)).DocumentAsync();

        closed.FindByTestId("budget-proposals").ShouldBeNull();
        other.FindByTestId("budget-proposals").ShouldBeNull();
        other.FindByTestId("budget-proposal").ShouldBeNull();
    }

    [Test]
    public async Task AYearWithNoBudgetShowsNoProposals()
    {
        await using Setup setup = await SetupAsync();
        int noBudget = TestYears.Next();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={noBudget}&panel=proposals", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-create-offer").ShouldNotBeNull();
        page.FindByTestId("budget-proposals").ShouldBeNull();
        page.FindByTestId("budget-proposal-add-form").ShouldBeNull();
    }

    [Test]
    public async Task AMemberCreatesAProposal()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage created = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/proposals", [new("name", " New school ")]);
        ProposalDto proposal = (await setup.ListAsync()).Single();
        using JsonDocument triggers = JsonDocument.Parse(created.Triggers());

        created.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Created New school.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        proposal.Name.ShouldBe("New school");
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    public async Task TheCreateFormRefusesABlankNameAndCreatesNothing(string name)
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/proposals", [new("name", name)]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.QuerySelector("form")!.GetAttribute("data-testid").ShouldBe("budget-proposal-add-form");
        form.QuerySelector("[name='name']")!.ClosestFieldError().ShouldContain("A proposal needs a name");
        ((IHtmlInputElement)form.ByTestId("budget-proposal-name-input")).Value.ShouldBe(name);
        (await setup.ListAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheCreateFormRefusesANameThatIsTooLong()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/proposals", [new("name", new string('x', 91))]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.QuerySelector("[name='name']")!.ClosestFieldError().ShouldContain("at most 90 characters");
        (await setup.ListAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task CreatingForAYearWithNoBudgetIsRefusedWithoutCreatingOne()
    {
        await using Setup setup = await SetupAsync();
        int noBudget = TestYears.Next();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{noBudget}/proposals", [new("name", "New school")]);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
        (await setup.Client.GetAsync($"/api/budgets/{noBudget}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheEditFormReplacesTheRowWithTheProposalsName()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto proposal = await setup.AddAsync("New school");

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/proposals/{proposal.Id}/edit");
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        form.QuerySelector("li form")!.GetAttribute("hx-put").ShouldBe($"/budgets/{setup.Year}/proposals/{proposal.Id}");
        ((IHtmlInputElement)form.ByTestId("budget-proposal-edit-name")).Value.ShouldBe("New school");
        form.ByTestId("budget-proposal-edit-cancel").GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/proposals/{proposal.Id}");
    }

    [Test]
    public async Task CancellingBringsBackTheRow()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto proposal = await setup.AddAsync("New school");

        IHtmlDocument row = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/proposals/{proposal.Id}")).DocumentAsync();

        row.ByTestId("budget-proposal-name").TextContent.Trim().ShouldBe("New school");
        row.FindByTestId("budget-proposal-edit-form").ShouldBeNull();
    }

    [Test]
    public async Task AMemberRenamesAProposal()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto proposal = await setup.AddAsync("New school");

        HttpResponseMessage saved = await setup.Client.HtmxAsync(
            HttpMethod.Put, $"/budgets/{setup.Year}/proposals/{proposal.Id}", [new("name", "Big school")]);
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Saved Big school.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        (await setup.ListAsync()).Single().Name.ShouldBe("Big school");
    }

    [Test]
    [Arguments("", "A proposal needs a name")]
    [Arguments("   ", "A proposal needs a name")]
    public async Task TheEditFormRefusesABlankNameAndChangesNothing(string name, string message)
    {
        await using Setup setup = await SetupAsync();
        ProposalDto proposal = await setup.AddAsync("Old name");

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Put, $"/budgets/{setup.Year}/proposals/{proposal.Id}", [new("name", name)]);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("budget-proposal-editing").ShouldNotBeNull();
        form.QuerySelector("[name='name']")!.ClosestFieldError().ShouldContain(message);
        ((IHtmlInputElement)form.ByTestId("budget-proposal-edit-name")).Value.ShouldBe(name);
        (await setup.ListAsync()).Single().Name.ShouldBe("Old name");
    }

    [Test]
    public async Task AMemberDropsAProposalAndTheOthersStay()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto school = await setup.AddAsync("New school");
        await setup.AddAsync("Zoo trip");

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/{school.Id}");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Dropped New school.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        (await setup.ListAsync()).Select(p => p.Name).ShouldBe(["Zoo trip"]);
    }

    [Test]
    public async Task AProposalThatHasGoneCannotBeShownRenamedOrDropped()
    {
        await using Setup setup = await SetupAsync();
        string url = $"/budgets/{setup.Year}/proposals/{Guid.NewGuid()}";

        HttpResponseMessage edit = await setup.Client.HtmxAsync(HttpMethod.Get, $"{url}/edit");
        HttpResponseMessage row = await setup.Client.HtmxAsync(HttpMethod.Get, url);
        HttpResponseMessage rename = await setup.Client.HtmxAsync(HttpMethod.Put, url, [new("name", "Gone")]);
        HttpResponseMessage drop = await setup.Client.HtmxAsync(HttpMethod.Delete, url);

        foreach (HttpResponseMessage response in new[] { edit, row, rename, drop })
        {
            using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("The budget has no such proposal.");
            triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }

        (await setup.ListAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task TheProposalPagesAnswerNotFoundWhileTheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        string url = $"/budgets/{TestYears.Next()}/proposals";
        Guid id = Guid.NewGuid();

        HttpResponseMessage[] responses =
        [
            await client.HtmxAsync(HttpMethod.Post, url, [new("name", "New school")]),
            await client.HtmxAsync(HttpMethod.Get, $"{url}/{id}"),
            await client.HtmxAsync(HttpMethod.Get, $"{url}/{id}/edit"),
            await client.HtmxAsync(HttpMethod.Put, $"{url}/{id}", [new("name", "School")]),
            await client.HtmxAsync(HttpMethod.Delete, $"{url}/{id}")
        ];

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, At(year, 7));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

        return new Setup(factory, client, year);
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public async Task<ProposalDto> AddAsync(string name)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest(name), Cancellation);
            response.EnsureSuccessStatusCode();

            return (await response.Content.ReadFromJsonAsync<ProposalDto>(Cancellation))!;
        }

        public async Task<IReadOnlyList<ProposalDto>> ListAsync() =>
            (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>($"/api/budgets/{year}/proposals", Cancellation))!;

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
