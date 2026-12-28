using Menlo.AI.Extensions;
using Menlo.AI.Interfaces;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json.Nodes;

namespace Menlo.AI.Tests.Services;

public sealed class MerchantMapperTests
{
    private static readonly LineOption Fuel = new(LineId.NewId(), "Transport / Fuel");
    private static readonly LineOption Groceries = new(LineId.NewId(), "Food / Groceries");

    private readonly StubLlamaServer _llama = new();

    [Test]
    public async Task EachMerchantGetsALineOrNothing()
    {
        _llama.Reply = """
            { "merchants": [ { "merchant": 1, "line": "L2" }, { "merchant": 2, "line": "unsorted" }, { "merchant": 3, "line": "L1" } ] }
            """;

        IReadOnlyList<LineId?> lines = await MapAsync("Corner Shop", " Who Knows ", "Garage");

        JsonObject body = _llama.Requests.Single().Body;
        lines.ShouldBe([Groceries.Id, null, Fuel.Id]);
        body["messages"]!.AsArray().Single()!["content"]!.GetValue<string>().ShouldEndWith(
            "\n\nBudget lines:\nL1: Transport / Fuel\nL2: Food / Groceries\n\nPayments:\n1: Corner Shop\n2: Who Knows\n3: Garage\n",
            customMessage: "only the names go to the model");
        body["response_format"]!["json_schema"]!["schema"]!["properties"]!["merchants"]!["items"]!["properties"]!["line"]!["enum"]!
            .AsArray().Select(key => key!.GetValue<string>()).ShouldBe(["L1", "L2", "unsorted"]);
    }

    [Test]
    [Arguments("Sorry, I cannot do that.")]
    [Arguments("[]")]
    [Arguments("{ \"merchants\": \"none\" }")]
    [Arguments("")]
    [Arguments("{ \"merchants\": [ { \"merchant\": 1, \"line\": \"L9\" }, { \"merchant\": 5, \"line\": \"L1\" }, { \"line\": \"L1\" }, { \"merchant\": 2, \"line\": 1 } ] }")]
    public async Task AReplyThatWasNotOfferedLeavesTheLinesEmpty(string reply)
    {
        _llama.Reply = reply;

        (await MapAsync("Corner Shop", "Garage")).ShouldBe([null, null]);
    }

    [Test]
    public async Task NothingIsAskedWithoutLinesAndNoMoreThanACallMayHold()
    {
        using IHost host = BuildHost();
        using IServiceScope scope = host.Services.CreateScope();
        IMerchantMapper mapper = scope.ServiceProvider.GetRequiredService<IMerchantMapper>();

        IReadOnlyList<LineId?> lines = await mapper.MapAsync(["Corner Shop"], []);
        Exception? tooMany = await Catch.ExceptionAsync(() => mapper.MapAsync([.. Enumerable.Repeat("Shop", 21)], [Fuel]));

        lines.ShouldBe([null]);
        tooMany.ShouldBeOfType<ArgumentOutOfRangeException>();
        _llama.Requests.ShouldBeEmpty();
    }

    [Test]
    public async Task AModelThatIsDownIsAnError()
    {
        _llama.FailWith = HttpStatusCode.ServiceUnavailable;

        (await Catch.ExceptionAsync(() => MapAsync("Corner Shop"))).ShouldNotBeNull();
    }

    private async Task<IReadOnlyList<LineId?>> MapAsync(params string[] merchants)
    {
        using IHost host = BuildHost();
        using IServiceScope scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMerchantMapper>().MapAsync(merchants, [Fuel, Groceries]);
    }

    private IHost BuildHost()
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Menlo:AI:Endpoint"] = "http://llama.test/v1" });
        builder.AddMenloAi();
        builder.Services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(_llama)));
        return builder.Build();
    }
}
