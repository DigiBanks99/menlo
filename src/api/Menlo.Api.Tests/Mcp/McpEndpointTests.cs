using Menlo.Application.Auth;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using NSubstitute;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Menlo.Api.Tests.Mcp;

public sealed class McpEndpointTests : TestFixture, IDisposable
{
    private const string MemberOid = "00000000-0000-4000-8000-0000000000aa";

    private readonly McpTestIssuer _issuer = new();
    private readonly User _member = User.Create(
        new ExternalUserId(MemberOid),
        "member@example.com",
        "Test Member",
        new DateTimeOffset(2026, 11, 15, 8, 30, 0, TimeSpan.Zero)).Value;
    private readonly McpTestFactory _factory;
    private readonly HttpClient _client;

    public McpEndpointTests()
    {
        _factory = new McpTestFactory(_issuer, mcpOn: true, _member);
        _client = _factory.CreateClient();
    }

    [Test]
    public async Task GivenNoToken_WhenCallingMcp()
    {
        HttpResponseMessage response = await Post(token: null, InitializeBody);

        ItShouldHaveBeenUnauthorised(response);
        ItShouldHavePointedAtTheMetadata(response);
    }

    [Test]
    public async Task GivenATokenFromTheWrongTenantOrAudience_WhenCallingMcp()
    {
        HttpResponseMessage wrongIssuer = await Post(_issuer.Issue(issuer: "https://login.test/other-tenant/v2.0"), InitializeBody);
        HttpResponseMessage wrongAudience = await Post(_issuer.Issue(audience: "another-api"), InitializeBody);
        HttpResponseMessage wrongTid = await Post(_issuer.Issue(tid: "another-tenant"), InitializeBody);

        wrongIssuer.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        wrongAudience.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        wrongTid.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task GivenATokenWithoutTheScope_WhenCallingMcp()
    {
        HttpResponseMessage noScp = await Post(_issuer.Issue(scp: null, roles: ["Menlo.Admin"]), InitializeBody);
        HttpResponseMessage otherScope = await Post(_issuer.Issue(scp: "user_impersonation"), InitializeBody);

        noScp.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        otherScope.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task GivenAValidTokenWithAnUnknownOid_WhenCallingMcp()
    {
        HttpResponseMessage response = await Post(_issuer.Issue(oid: "00000000-0000-4000-8000-0000000000bb"), InitializeBody);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current!.Execution.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        body.ShouldContain("Auth.McpUserNotFound");
        body.ShouldContain("Sign in to Menlo in the browser first.");
        await _factory.Context!.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Test]
    public async Task GivenAKnownOidFromAnotherTenant_WhenCallingMcp()
    {
        HttpResponseMessage response = await Post(_issuer.Issue(tid: "another-tenant"), InitializeBody);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await _factory.Context!.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Test]
    public async Task GivenAKnownOidAndADifferentSub_WhenCallingWhoAmI()
    {
        HttpResponseMessage response = await Post(
            _issuer.Issue(sub: "a-sub-that-is-not-stored"),
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"who_am_i","arguments":{}}}""");
        JsonElement result = (await ReadRpc(response)).GetProperty("result");

        ItShouldHaveSucceeded(response);
        result.TryGetProperty("isError", out JsonElement isError).ShouldBeFalse(isError.ToString());
        JsonElement member = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        member.GetProperty("userId").GetGuid().ShouldBe(_member.Id.Value);
        member.GetProperty("displayName").GetString().ShouldBe("Test Member");
        member.GetProperty("email").GetString().ShouldBe("member@example.com");
    }

    [Test]
    public async Task GivenAValidToken_WhenListingTools()
    {
        HttpResponseMessage response = await Post(
            _issuer.Issue(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        JsonElement tools = (await ReadRpc(response)).GetProperty("result").GetProperty("tools");

        ItShouldHaveSucceeded(response);
        tools.EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ShouldBe(
            ["who_am_i", "create_budget", "delete_budget", "list_categories", "list_members", "list_beneficiary_tags", "list_rental_units", "add_rental_units", "rename_rental_units", "set_rental_shares", "list_payslips", "add_payslips", "rename_payslips", "remove_payslips", "add_categories", "change_categories", "remove_categories", "add_beneficiary_tags", "rename_beneficiary_tags", "add_lines", "change_lines", "remove_lines", "change_payers", "commit_amounts", "add_seasonal_variations", "list_triggers", "add_triggers", "change_triggers", "realize_triggers", "remove_triggers", "add_conditional_changes", "remove_conditional_changes", "add_triggered_payers", "remove_triggered_payers", "add_triggered_rental_shares", "remove_triggered_rental_shares", "set_event_amounts", "remove_event_amounts", "add_yearly_changes", "remove_yearly_changes", "remove_seasonal_variations", "set_overrides", "remove_overrides", "get_budget", "get_totals", "get_home_loan", "set_up_home_loan", "remove_home_loan", "add_product_groups", "list_proposals", "preview_proposals", "add_proposals", "rename_proposals", "add_proposal_changes", "change_proposal_changes", "remove_proposal_changes"],
            ignoreOrder: true);
    }

    [Test]
    [Arguments("get_home_loan", true, null)]
    [Arguments("set_up_home_loan", false, false)]
    [Arguments("remove_home_loan", false, true)]
    public async Task GivenAValidToken_WhenReadingWhatAHomeLoanToolDoes(string name, bool readOnly, bool? destructive)
    {
        HttpResponseMessage response = await Post(
            _issuer.Issue(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        JsonElement tools = (await ReadRpc(response)).GetProperty("result").GetProperty("tools");
        JsonElement annotations = tools.EnumerateArray().Single(tool => tool.GetProperty("name").GetString() == name).GetProperty("annotations");

        annotations.GetProperty("readOnlyHint").GetBoolean().ShouldBe(readOnly);
        (annotations.TryGetProperty("destructiveHint", out JsonElement hint) ? hint.GetBoolean() : (bool?)null).ShouldBe(destructive);
    }

    [Test]
    public async Task GivenAValidToken_WhenLookingForAToolThatCommitsOrDismissesAProposal()
    {
        HttpResponseMessage response = await Post(
            _issuer.Issue(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        JsonElement tools = (await ReadRpc(response)).GetProperty("result").GetProperty("tools");
        Dictionary<string, string> proposalTools = tools.EnumerateArray()
            .Where(t => t.GetProperty("name").GetString()!.Contains("proposal", StringComparison.Ordinal))
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("description").GetString()!);

        ItShouldHaveNone();
        ItShouldSayAMemberDoesThatInTheApp();

        void ItShouldHaveNone() => proposalTools.Keys.ShouldBe(
            ["list_proposals", "preview_proposals", "add_proposals", "rename_proposals", "add_proposal_changes", "change_proposal_changes", "remove_proposal_changes"],
            ignoreOrder: true);

        void ItShouldSayAMemberDoesThatInTheApp()
        {
            foreach (string tool in new[] { "list_proposals", "add_proposals", "add_proposal_changes" })
            {
                proposalTools[tool].ShouldContain("A member commits or dismisses a proposal in the Menlo app; there is no tool for it.");
                proposalTools[tool].ShouldContain("Don't make the same changes in the budget itself instead, unless the member asks for that.");
            }
        }
    }

    [Test]
    public async Task GivenAValidToken_WhenListingToolsAndTheirDescriptions()
    {
        HttpResponseMessage response = await Post(
            _issuer.Issue(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        JsonElement tools = (await ReadRpc(response)).GetProperty("result").GetProperty("tools");

        string[] text = [.. tools.EnumerateArray().Select(t => $"{t.GetProperty("name").GetString()} {t.GetProperty("description").GetString()}")];

        ItShouldNeverCallTheBudgetAPlan();

        void ItShouldNeverCallTheBudgetAPlan() => text.ShouldAllBe(t => !t.Contains("plan", StringComparison.OrdinalIgnoreCase));
    }

    [Test]
    public async Task GivenAValidToken_WhenReadingTheRealizeTriggersDescription()
    {
        HttpResponseMessage response = await Post(
            _issuer.Issue(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        JsonElement tools = (await ReadRpc(response)).GetProperty("result").GetProperty("tools");
        string description = tools.EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == "realize_triggers")
            .GetProperty("description").GetString()!;

        description.ShouldContain("A trigger can't be put back by the agent: the household does that on the triggers page.");
    }

    [Test]
    public async Task GivenAValidToken_WhenReadingTheAddLinesDescription()
    {
        HttpResponseMessage response = await Post(
            _issuer.Issue(),
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        JsonElement tools = (await ReadRpc(response)).GetProperty("result").GetProperty("tools");
        JsonElement addLine = tools.EnumerateArray().Single(t => t.GetProperty("name").GetString() == "add_lines");
        string description = addLine.GetProperty("description").GetString()!;
        string lineType = addLine.GetProperty("inputSchema").GetProperty("properties").GetProperty("items").GetProperty("items").GetProperty("properties").GetProperty("lineType").GetProperty("description").GetString()!;

        ItShouldExplainEachLineType();
        ItShouldSayEventAmountsAreSetWithSetEventAmounts();

        void ItShouldExplainEachLineType() => description.ShouldSatisfyAllConditions(
            d => d.ShouldContain("'fixed' (the same amount every month)"),
            d => d.ShouldContain("'variable' (spending that moves"),
            d => d.ShouldContain("'provision' (a yearly amount"));

        void ItShouldSayEventAmountsAreSetWithSetEventAmounts() => new[] { description, lineType }.ShouldAllBe(t => t.Contains("'event'") && t.Contains("set_event_amounts"));
    }

    [Test]
    public async Task GivenTheConnectorIsOn_WhenReadingTheProtectedResourceMetadata()
    {
        HttpResponseMessage response = await _client.GetAsync("/.well-known/oauth-protected-resource", TestContext.Current!.Execution.CancellationToken);
        JsonElement metadata = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current!.Execution.CancellationToken)).RootElement;

        ItShouldHaveSucceeded(response);
        metadata.GetProperty("resource").GetString().ShouldBe("https://localhost/mcp");
        metadata.GetProperty("authorization_servers")[0].GetString()
            .ShouldBe($"https://login.microsoftonline.com/{McpTestIssuer.TenantId}/v2.0");
        metadata.GetProperty("scopes_supported")[0].GetString().ShouldBe($"api://{McpTestIssuer.Audience}/mcp.access");
        metadata.GetProperty("bearer_methods_supported")[0].GetString().ShouldBe("header");
    }

    [Test]
    public async Task GivenTheConnectorIsOff_WhenCallingMcpOrReadingTheMetadata()
    {
        using McpTestFactory off = new(_issuer, mcpOn: false, _member);
        using HttpClient client = off.CreateClient();
        using HttpRequestMessage mcp = Request(_issuer.Issue(), InitializeBody);

        HttpResponseMessage mcpResponse = await client.SendAsync(mcp, TestContext.Current!.Execution.CancellationToken);
        HttpResponseMessage metadata = await client.GetAsync("/.well-known/oauth-protected-resource", TestContext.Current!.Execution.CancellationToken);

        mcpResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        metadata.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task GivenACookieSession_WhenCallingMcp()
    {
        using TestWebApplicationFactory cookie = new()
        {
            ConfigurationOverrides = new Dictionary<string, string?> { ["Features:Mcp"] = "true" }
        };
        using HttpClient client = cookie.CreateClient();

        HttpResponseMessage response = await client.SendAsync(Request(token: null, InitializeBody), TestContext.Current!.Execution.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async Task GivenABearerToken_WhenCallingTheApi()
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/ai/health");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _issuer.Issue());

        HttpResponseMessage response = await _client.SendAsync(request, TestContext.Current!.Execution.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private const string InitializeBody =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""";

    private static HttpRequestMessage Request(string? token, string body)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private async Task<HttpResponseMessage> Post(string? token, string body)
    {
        using HttpRequestMessage request = Request(token, body);
        return await _client.SendAsync(request, TestContext.Current!.Execution.CancellationToken);
    }

    /// <summary>Reads a JSON-RPC reply, which comes as plain JSON or as one server-sent event.</summary>
    private static async Task<JsonElement> ReadRpc(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync(TestContext.Current!.Execution.CancellationToken);
        string json = body.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith("data:", StringComparison.Ordinal)) is { } data
            ? data["data:".Length..].Trim()
            : body;
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static void ItShouldHavePointedAtTheMetadata(HttpResponseMessage response) =>
        response.Headers.WwwAuthenticate.ToString()
            .ShouldContain("resource_metadata=\"https://localhost/.well-known/oauth-protected-resource\"");

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
