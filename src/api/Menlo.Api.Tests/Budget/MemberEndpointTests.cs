using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// <c>GET /api/members</c> against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class MemberEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberListsTheMembersWhoHaveSignedIn()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string prefix = $"Zz{Guid.NewGuid():N}";
        User later = await UserApiTestData.ProvisionUserAsync(factory.Services, $"external-{Guid.NewGuid():N}", $"{Guid.NewGuid():N}@menlo.app", $"{prefix} b");
        User earlier = await UserApiTestData.ProvisionUserAsync(factory.Services, $"external-{Guid.NewGuid():N}", $"{Guid.NewGuid():N}@menlo.app", $"{prefix} A");

        List<MemberDto>? members = await client.GetFromJsonAsync<List<MemberDto>>("/api/members", Json, Cancellation);

        ItShouldListThemByName();
        ItShouldIncludeTheMemberWhoAsked();

        void ItShouldListThemByName() => members.ShouldNotBeNull()
            .Where(m => m.DisplayName.StartsWith(prefix))
            .ShouldBe([new MemberDto(earlier.Id.Value, $"{prefix} A"), new MemberDto(later.Id.Value, $"{prefix} b")]);

        void ItShouldIncludeTheMemberWhoAsked() => members!
            .ShouldContain(m => m.DisplayName == TestAuthHandler.DefaultName);
    }

    [Test]
    public async Task TheMembersDoNotShowEmailAddresses()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        string body = await client.GetStringAsync("/api/members", Cancellation);
        using JsonDocument document = JsonDocument.Parse(body);

        ItShouldShowOnlyTheIdAndName();

        void ItShouldShowOnlyTheIdAndName() => document.RootElement.EnumerateArray()
            .Select(member => member.EnumerateObject().Select(property => property.Name).Order().ToList())
            .ShouldAllBe(names => names.SequenceEqual(new[] { "displayName", "id" }));
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync("/api/members", Cancellation);

        ItShouldHideTheEndpoint();

        void ItShouldHideTheEndpoint() => response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInListsTheMembers()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.GetAsync("/api/members", Cancellation);

        ItShouldTurnThemAway();

        void ItShouldTurnThemAway() => response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
