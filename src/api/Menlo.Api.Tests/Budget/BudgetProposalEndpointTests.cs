using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The proposal endpoints under <c>/api/budgets/{year}/proposals</c>, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetProposalEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberCreatesAProposalAndItIsStored()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);

        HttpResponseMessage response = await CreateAsync(client, year, new CreateProposalRequest("  Move to the new school "));
        ProposalDto? created = await response.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation);
        IReadOnlyList<Proposal> stored = await StoredAsync(factory, year);

        ItShouldAnswerCreatedWithTheProposal();
        ItShouldPointToTheProposal();
        ItShouldStoreIt();

        void ItShouldAnswerCreatedWithTheProposal() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPointToTheProposal() => response.Headers.Location.ShouldBe(
            new Uri($"/api/budgets/{year}/proposals/{created!.Id}", UriKind.Relative));

        void ItShouldStoreIt() => stored.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Id.Value.ShouldBe(created!.Id),
            p => p.Name.ShouldBe("Move to the new school"),
            _ => created!.Name.ShouldBe("Move to the new school"));
    }

    [Test]
    public async Task AProposalIsRenamedAndTheListShowsItByName()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        ProposalDto zebra = await CreatedAsync(client, year, new CreateProposalRequest("Zebra"));
        ProposalDto holiday = await CreatedAsync(client, year, new CreateProposalRequest("Holiday"));

        HttpResponseMessage renamed = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/proposals/{zebra.Id}", new RenameProposalRequest("Alpha"), Cancellation);
        ProposalDto? renamedDto = await renamed.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation);
        IReadOnlyList<ProposalDto>? listed = await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year}/proposals", Json, Cancellation);
        IReadOnlyList<Proposal> stored = await StoredAsync(factory, year);

        renamed.StatusCode.ShouldBe(HttpStatusCode.OK);
        renamedDto.ShouldNotBeNull().ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(zebra.Id),
            p => p.Name.ShouldBe("Alpha"));
        listed.ShouldNotBeNull().Select(p => p.Name).ShouldBe(["Alpha", "Holiday"]);
        stored.Single(p => p.Id.Value == zebra.Id).Name.ShouldBe("Alpha");
        stored.Single(p => p.Id.Value == holiday.Id).Name.ShouldBe("Holiday");
    }

    [Test]
    public async Task AnEmptyYearListsNoProposals()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);

        IReadOnlyList<ProposalDto>? listed = await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year}/proposals", Json, Cancellation);

        listed.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Test]
    public async Task ADismissedProposalIsDeletedAndTheOthersAndThePlanStay()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        ProposalDto keep = await CreatedAsync(client, year, new CreateProposalRequest("Keep"));
        ProposalDto dismiss = await CreatedAsync(client, year, new CreateProposalRequest("Dismiss"));

        HttpResponseMessage dismissed = await client.DeleteAsync($"/api/budgets/{year}/proposals/{dismiss.Id}", Cancellation);
        HttpResponseMessage again = await client.DeleteAsync($"/api/budgets/{year}/proposals/{dismiss.Id}", Cancellation);
        HttpResponseMessage renameDismissed = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/proposals/{dismiss.Id}", new RenameProposalRequest("Back"), Cancellation);
        IReadOnlyList<Proposal> stored = await StoredAsync(factory, year);
        HttpResponseMessage budget = await client.GetAsync($"/api/budgets/{year}", Cancellation);

        dismissed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        again.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        renameDismissed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        stored.ShouldHaveSingleItem().Id.Value.ShouldBe(keep.Id);
        budget.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task AnInvalidNameIsRefusedWith400AndSaysWhy()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        ProposalDto holiday = await CreatedAsync(client, year, new CreateProposalRequest("Holiday"));

        HttpResponseMessage[] refusedCreates =
        [
            await CreateAsync(client, year, new CreateProposalRequest(null)),
            await CreateAsync(client, year, new CreateProposalRequest("   ")),
            await CreateAsync(client, year, new CreateProposalRequest(new string('a', 91)))
        ];
        HttpResponseMessage[] refusedRenames =
        [
            await client.PatchAsJsonAsync($"/api/budgets/{year}/proposals/{holiday.Id}", new RenameProposalRequest(null), Cancellation),
            await client.PatchAsJsonAsync($"/api/budgets/{year}/proposals/{holiday.Id}", new RenameProposalRequest(" "), Cancellation),
            await client.PatchAsJsonAsync($"/api/budgets/{year}/proposals/{holiday.Id}", new RenameProposalRequest(new string('a', 91)), Cancellation)
        ];
        using JsonDocument problem = JsonDocument.Parse(await refusedCreates[1].Content.ReadAsStringAsync(Cancellation));
        IReadOnlyList<Proposal> stored = await StoredAsync(factory, year);

        ItShouldRefuseEveryOneWith400();
        ItShouldSayWhy();
        ItShouldChangeNothing();

        void ItShouldRefuseEveryOneWith400() => refusedCreates.Concat(refusedRenames)
            .ShouldAllBe(r => r.StatusCode == HttpStatusCode.BadRequest);

        void ItShouldSayWhy() => problem.RootElement.ShouldSatisfyAllConditions(
            p => p.GetProperty("code").GetString().ShouldBe("Budget.InvalidProposalName"),
            p => p.GetProperty("title").GetString().ShouldBe("The proposal can't be created"));

        void ItShouldChangeNothing() => stored.ShouldHaveSingleItem().Name.ShouldBe("Holiday");
    }

    [Test]
    public async Task AMissingBudgetOrProposalAnswers404WithAProblem()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid missing = Guid.NewGuid();

        HttpResponseMessage[] noBudget =
        [
            await client.GetAsync($"/api/budgets/{year}/proposals", Cancellation),
            await CreateAsync(client, year, new CreateProposalRequest("Holiday")),
            await client.PatchAsJsonAsync($"/api/budgets/{year}/proposals/{missing}", new RenameProposalRequest("Name"), Cancellation),
            await client.DeleteAsync($"/api/budgets/{year}/proposals/{missing}", Cancellation)
        ];
        using JsonDocument noBudgetProblem = JsonDocument.Parse(await noBudget[1].Content.ReadAsStringAsync(Cancellation));
        await CreateBudgetAsync(client, year);
        HttpResponseMessage[] noProposal =
        [
            await client.PatchAsJsonAsync($"/api/budgets/{year}/proposals/{missing}", new RenameProposalRequest("Name"), Cancellation),
            await client.DeleteAsync($"/api/budgets/{year}/proposals/{missing}", Cancellation)
        ];
        using JsonDocument noProposalProblem = JsonDocument.Parse(await noProposal[0].Content.ReadAsStringAsync(Cancellation));

        noBudget.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
        noProposal.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
        noBudgetProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.NotFound");
        noProposalProblem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.ProposalNotFound");
    }

    [Test]
    public async Task AProposalOfAnotherYearCantBeChanged()
    {
        int year = TestYears.Next();
        int otherYear = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        await CreateBudgetAsync(client, otherYear);
        ProposalDto theirs = await CreatedAsync(client, otherYear, new CreateProposalRequest("Theirs"));

        HttpResponseMessage rename = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/proposals/{theirs.Id}", new RenameProposalRequest("Mine"), Cancellation);
        HttpResponseMessage dismiss = await client.DeleteAsync($"/api/budgets/{year}/proposals/{theirs.Id}", Cancellation);
        IReadOnlyList<Proposal> stored = await StoredAsync(factory, otherYear);

        new[] { rename, dismiss }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
        stored.ShouldHaveSingleItem().Name.ShouldBe("Theirs");
    }

    [Test]
    public async Task AMalformedProposalIdAnswers404()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);

        HttpResponseMessage rename = await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/proposals/not-a-guid", new RenameProposalRequest("Name"), Cancellation);
        HttpResponseMessage dismiss = await client.DeleteAsync($"/api/budgets/{year}/proposals/not-a-guid", Cancellation);

        new[] { rename, dismiss }.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task YearCopyCarriesTheProposalsWithTheirNames()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await CreateBudgetAsync(client, year);
        ProposalDto holiday = await CreatedAsync(client, year, new CreateProposalRequest("Holiday"));

        HttpResponseMessage copy = await client.PostAsync($"/api/budgets/{year}/copy", null, Cancellation);
        IReadOnlyList<Proposal> next = await StoredAsync(factory, year + 1);
        IReadOnlyList<Proposal> current = await StoredAsync(factory, year);

        copy.IsSuccessStatusCode.ShouldBeTrue();
        next.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Name.ShouldBe("Holiday"),
            p => p.Id.Value.ShouldNotBe(holiday.Id));
        current.ShouldHaveSingleItem().Id.Value.ShouldBe(holiday.Id);
    }

    [Test]
    public async Task TheProposalEndpointsAnswer404WhileTheBudgetFeatureIsOff()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" },
            MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = Guid.NewGuid();

        HttpResponseMessage[] responses =
        [
            await client.GetAsync($"/api/budgets/{year}/proposals", Cancellation),
            await CreateAsync(client, year, new CreateProposalRequest("Holiday")),
            await client.PatchAsJsonAsync($"/api/budgets/{year}/proposals/{id}", new RenameProposalRequest("Name"), Cancellation),
            await client.DeleteAsync($"/api/budgets/{year}/proposals/{id}", Cancellation)
        ];

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NotFound);
    }

    private static async Task CreateBudgetAsync(HttpClient client, int year) =>
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, int year, CreateProposalRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/proposals", request, Cancellation);

    private static async Task<ProposalDto> CreatedAsync(HttpClient client, int year, CreateProposalRequest request)
    {
        HttpResponseMessage response = await CreateAsync(client, year, request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProposalDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<IReadOnlyList<Proposal>> StoredAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
        return [.. budget.Proposals];
    }
}
