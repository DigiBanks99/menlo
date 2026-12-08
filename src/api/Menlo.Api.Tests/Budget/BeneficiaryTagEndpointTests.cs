using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>GET</c>, <c>POST</c> and <c>PATCH /api/beneficiary-tags</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BeneficiaryTagEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    // The database is shared by the whole test session and tag names are unique, so each test names its own tags
    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}";

    [Test]
    public async Task AMemberCreatesATag()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string name = Unique("Child A");

        HttpResponseMessage response = await CreateAsync(client, $"  {name} ");
        BeneficiaryTagDto? tag = await response.Content.ReadFromJsonAsync<BeneficiaryTagDto>(Json, Cancellation);

        ItShouldBeCreated();
        ItShouldPointToTheTag();
        ItShouldKeepTheTrimmedName();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPointToTheTag() => response.Headers.Location
            .ShouldBe(new Uri($"/api/beneficiary-tags/{tag!.Id}", UriKind.Relative));

        void ItShouldKeepTheTrimmedName() => tag.ShouldNotBeNull().ShouldSatisfyAllConditions(
            t => t.Id.ShouldNotBe(Guid.Empty),
            t => t.Name.ShouldBe(name));
    }

    [Test]
    public async Task AMemberListsTheTags()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string prefix = Guid.NewGuid().ToString("N");
        BeneficiaryTagDto second = await CreateTagAsync(client, $"{prefix} b");
        BeneficiaryTagDto first = await CreateTagAsync(client, $"{prefix} A");

        List<BeneficiaryTagDto>? tags = await client.GetFromJsonAsync<List<BeneficiaryTagDto>>("/api/beneficiary-tags", Json, Cancellation);

        ItShouldListThemByName();

        void ItShouldListThemByName() => tags.ShouldNotBeNull()
            .Where(t => t.Name.StartsWith(prefix))
            .ShouldBe([first, second]);
    }

    [Test]
    public async Task AMemberCreatesATagWithATakenName()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string name = Unique("Child A");
        await CreateTagAsync(client, name);

        HttpResponseMessage response = await CreateAsync(client, name.ToUpperInvariant());
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.BeneficiaryTagNameTaken"));
    }

    [Test]
    public async Task TwoMembersCreateATagWithTheSameNameAtOnce()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient first = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        using HttpClient second = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string name = Unique("Child A");

        HttpResponseMessage[] responses = await Task.WhenAll(CreateAsync(first, name), CreateAsync(second, name.ToUpperInvariant()));

        ItShouldCreateOneTag();
        ItShouldRefuseTheOtherWithAConflict();

        void ItShouldCreateOneTag() => responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);

        void ItShouldRefuseTheOtherWithAConflict() => responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(1);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task AMemberCreatesATagWithoutAName(string? name)
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await CreateAsync(client, name);
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.BadRequest),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.InvalidBeneficiaryTagName"));
    }

    [Test]
    public async Task AMemberCreatesATagWithANameTooLong()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await CreateAsync(client, new string('a', 101));

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMemberRenamesATag()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        BeneficiaryTagDto tag = await CreateTagAsync(client, Unique("Child A"));
        string renamed = Unique("Sam");

        HttpResponseMessage response = await RenameAsync(client, tag.Id, $" {renamed} ");
        BeneficiaryTagDto? answer = await response.Content.ReadFromJsonAsync<BeneficiaryTagDto>(Json, Cancellation);
        List<BeneficiaryTagDto>? tags = await client.GetFromJsonAsync<List<BeneficiaryTagDto>>("/api/beneficiary-tags", Json, Cancellation);

        ItShouldBeRenamed();
        ItShouldKeepItsIdentity();

        void ItShouldBeRenamed() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            _ => answer.ShouldBe(new BeneficiaryTagDto(tag.Id, renamed)));

        void ItShouldKeepItsIdentity() => tags.ShouldNotBeNull().Where(t => t.Id == tag.Id)
            .ShouldHaveSingleItem().Name.ShouldBe(renamed);
    }

    [Test]
    public async Task AMemberRenamesATagToItsOwnNameInAnotherCase()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string name = Unique("child a");
        BeneficiaryTagDto tag = await CreateTagAsync(client, name);

        HttpResponseMessage response = await RenameAsync(client, tag.Id, name.ToUpperInvariant());
        BeneficiaryTagDto? answer = await response.Content.ReadFromJsonAsync<BeneficiaryTagDto>(Json, Cancellation);

        ItShouldBeRenamed();

        void ItShouldBeRenamed() => answer.ShouldBe(new BeneficiaryTagDto(tag.Id, name.ToUpperInvariant()));
    }

    [Test]
    public async Task AMemberRenamesATagToAnotherTagsName()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string taken = Unique("Child A");
        await CreateTagAsync(client, taken);
        BeneficiaryTagDto tag = await CreateTagAsync(client, Unique("Child B"));

        HttpResponseMessage response = await RenameAsync(client, tag.Id, taken.ToLowerInvariant());
        using JsonDocument problem = await ReadProblemAsync(response);
        List<BeneficiaryTagDto>? tags = await client.GetFromJsonAsync<List<BeneficiaryTagDto>>("/api/beneficiary-tags", Json, Cancellation);

        ItShouldBeRefused();
        ItShouldKeepTheName();

        void ItShouldBeRefused() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.BeneficiaryTagNameTaken"));

        void ItShouldKeepTheName() => tags.ShouldNotBeNull().ShouldContain(tag);
    }

    [Test]
    public async Task AMemberRenamesATagToNothing()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        BeneficiaryTagDto tag = await CreateTagAsync(client, Unique("Child A"));

        HttpResponseMessage response = await RenameAsync(client, tag.Id, "  ");

        ItShouldBeRefused();

        void ItShouldBeRefused() => response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMemberRenamesATagThatDoesNotExist()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await RenameAsync(client, Guid.NewGuid(), Unique("Sam"));
        using JsonDocument problem = await ReadProblemAsync(response);

        ItShouldFindNoTag();

        void ItShouldFindNoTag() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.NotFound),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.BeneficiaryTagNotFound"));
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        BeneficiaryTagDto tag = await CreateTagAsync(onClient, Unique("Child A"));
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage list = await offClient.GetAsync("/api/beneficiary-tags", Cancellation);
        HttpResponseMessage create = await CreateAsync(offClient, Unique("Child B"));
        HttpResponseMessage rename = await RenameAsync(offClient, tag.Id, Unique("Sam"));

        ItShouldHideEachEndpoint();

        void ItShouldHideEachEndpoint() => new[] { list, create, rename }
            .ShouldAllBe(response => response.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInUsesTheTags()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage list = await client.GetAsync("/api/beneficiary-tags", Cancellation);
        HttpResponseMessage create = await CreateAsync(client, "Child A");
        HttpResponseMessage rename = await RenameAsync(client, Guid.NewGuid(), "Sam");

        ItShouldTurnThemAway();

        void ItShouldTurnThemAway() => new[] { list, create, rename }
            .ShouldAllBe(response => response.StatusCode == HttpStatusCode.Unauthorized);
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string? name) =>
        client.PostAsJsonAsync("/api/beneficiary-tags", new BeneficiaryTagRequest(name), Cancellation);

    private static Task<HttpResponseMessage> RenameAsync(HttpClient client, Guid id, string? name) =>
        client.PatchAsJsonAsync($"/api/beneficiary-tags/{id}", new BeneficiaryTagRequest(name), Cancellation);

    private static async Task<BeneficiaryTagDto> CreateTagAsync(HttpClient client, string name)
    {
        HttpResponseMessage response = await CreateAsync(client, name);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<BeneficiaryTagDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
}
