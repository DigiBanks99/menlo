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
/// Committing a proposal and taking one change out of it from the rail, against a real PostgreSQL database; the
/// current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetProposalCommitPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AProposalWithChangesListsThemAndOffersCommitAndTakeOut()
    {
        await using Setup setup = await SetupAsync();
        ProposalChangeDto first = await setup.StageAsync(9, 1500m);
        await setup.StageAsync(11, 1700m);

        IHtmlDocument page = await setup.PageAsync();
        IElement row = page.ByTestId("budget-proposal");
        IElement[] changes = [.. row.QuerySelectorAll("[data-testid='budget-proposal-change']")];

        changes.Length.ShouldBe(2);
        Plain(changes[0].ByTestId("budget-proposal-change-text").TextContent.Trim()).ShouldBe("Rates: R 1 500.00 from September");
        changes[0].ByTestId("budget-proposal-take-out").GetAttribute("hx-delete")
            .ShouldBe($"/budgets/{setup.Year}/proposals/{setup.Proposal}/changes/{first.Id}");
        IElement commit = row.ByTestId("budget-proposal-commit");
        commit.GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/proposals/{setup.Proposal}/commit");
        commit.GetAttribute("hx-confirm")!.ShouldContain("New school");
    }

    [Test]
    public async Task AProposalWithNoChangesOffersNeitherCommitNorTakeOut()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync();

        page.FindByTestId("budget-proposal-commit").ShouldBeNull();
        page.FindByTestId("budget-proposal-change-list").ShouldBeNull();
    }

    [Test]
    public async Task TakingAChangeOutRemovesOnlyThatChange()
    {
        await using Setup setup = await SetupAsync();
        ProposalChangeDto first = await setup.StageAsync(9, 1500m);
        ProposalChangeDto second = await setup.StageAsync(11, 1700m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/{setup.Proposal}/changes/{first.Id}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(response).ShouldBe("Took the change out of the proposal.");
        Raised(response, "budget-changed").ShouldBeTrue();
        (await setup.ChangesAsync()).Select(c => c.Id).ShouldBe([second.Id]);
        (await setup.RatesAsync()).ShouldAllBe(amount => amount == 0m || amount == 1000m);
    }

    [Test]
    public async Task TakingOutAChangeThatIsGoneSaysSoAndReloads()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Delete, $"/budgets/{setup.Year}/proposals/{setup.Proposal}/changes/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(response).ShouldBe("error");
        Raised(response, "budget-changed").ShouldBeTrue();
    }

    [Test]
    public async Task CommittingAppliesTheChangesFromTheCurrentMonthAndDeletesTheProposal()
    {
        await using Setup setup = await SetupAsync();
        await setup.StageAsync(3, 1200m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Proposal}/commit");
        IReadOnlyList<decimal> rates = await setup.RatesAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Toast(response).ShouldBe("Committed New school. Its changes are in the plan.");
        Raised(response, "budget-changed").ShouldBeTrue();
        (await setup.ListAsync()).ShouldBeEmpty();
        // A change dated March starts in July, the current month
        rates.Skip(6).ShouldAllBe(amount => amount == 1200m);
        rates.Take(6).ShouldAllBe(amount => amount == 0m);
    }

    [Test]
    public async Task CommittingStopsWorkingOnAndPreviewingTheProposal()
    {
        await using Setup setup = await SetupAsync();
        await setup.StageAsync(9, 1500m);
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Proposal}/work")).EnsureSuccessStatusCode();
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Proposal}/on")).EnsureSuccessStatusCode();

        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{setup.Proposal}/commit")).EnsureSuccessStatusCode();
        IHtmlDocument page = await setup.PageAsync();

        page.FindByTestId("budget-work-banner").ShouldBeNull();
        page.FindByTestId("budget-preview-banner").ShouldBeNull();
        page.FindByTestId("budget-proposal").ShouldBeNull();
    }

    [Test]
    public async Task CommittingAProposalThatIsGoneSaysSoAndChangesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{Guid.NewGuid()}/commit");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ToastTone(response).ShouldBe("error");
        (await setup.ListAsync()).Count.ShouldBe(1);
    }

    [Test]
    public async Task CommittingForAYearWithNoBudgetSaysSo()
    {
        await using Setup setup = await SetupAsync();
        int noBudget = TestYears.Next();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{noBudget}/proposals/{setup.Proposal}/commit");
        HttpResponseMessage takeOut = await setup.Client.HtmxAsync(
            HttpMethod.Delete, $"/budgets/{noBudget}/proposals/{setup.Proposal}/changes/{Guid.NewGuid()}");

        ToastTone(response).ShouldBe("error");
        ToastTone(takeOut).ShouldBe("error");
    }

    [Test]
    public async Task TheCommitAndTakeOutPagesAnswerNotFoundWhileTheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        string url = $"/budgets/{TestYears.Next()}/proposals/{Guid.NewGuid()}";

        HttpResponseMessage commit = await client.HtmxAsync(HttpMethod.Post, $"{url}/commit");
        HttpResponseMessage takeOut = await client.HtmxAsync(HttpMethod.Delete, $"{url}/changes/{Guid.NewGuid()}");

        commit.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        takeOut.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // Amounts are grouped with a non-breaking space; compare them with plain ones
    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private static string? Toast(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString();
    }

    private static string? ToastTone(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString();
    }

    private static bool Raised(HttpResponseMessage response, string name)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.TryGetProperty(name, out _);
    }

    // A budget with a Home category and Rates, a fixed line planning 1 000.00 from July, and an empty proposal, New school
    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Commit Member");

        HttpResponseMessage category = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home", null), Cancellation);
        category.EnsureSuccessStatusCode();
        Guid categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!.Id;
        HttpResponseMessage line = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(categoryId, "Rates", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        line.EnsureSuccessStatusCode();
        Guid rates = (await line.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(7, [new LineAmountDto(rates, 1000m)]),
            Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage proposal = await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest("New school"), Cancellation);
        proposal.EnsureSuccessStatusCode();

        return new Setup(factory, client, year, rates, (await proposal.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation))!.Id);
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year, Guid rates, Guid proposal) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Guid Proposal => proposal;

        public async Task<IHtmlDocument> PageAsync() =>
            await (await client.GetAsync($"/budgets?year={year}&panel=proposals&open=all", Cancellation)).DocumentAsync();

        public async Task<ProposalChangeDto> StageAsync(int month, decimal amount)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/proposals/{proposal}/changes",
                new StageProposalChangeRequest(ProposalChangeKind.DatedChange, rates, month, amount),
                Json,
                Cancellation);
            response.EnsureSuccessStatusCode();

            return (await response.Content.ReadFromJsonAsync<ProposalChangeDto>(Json, Cancellation))!;
        }

        public async Task<IReadOnlyList<ProposalDto>> ListAsync() =>
            (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>($"/api/budgets/{year}/proposals", Json, Cancellation))!;

        public async Task<IReadOnlyList<ProposalChangeDto>> ChangesAsync() =>
            (await ListAsync()).Single(p => p.Id == proposal).Changes ?? [];

        public async Task<IReadOnlyList<decimal>> RatesAsync() =>
            (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation))!
                .Categories.SelectMany(c => c.Lines).Single(l => l.Id == rates).Months;

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
