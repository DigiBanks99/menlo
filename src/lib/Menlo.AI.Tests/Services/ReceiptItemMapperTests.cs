using Menlo.AI.Extensions;
using Menlo.AI.Interfaces;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json.Nodes;

namespace Menlo.AI.Tests.Services;

public sealed class ReceiptItemMapperTests
{
    private static readonly LineOption Water = new(LineId.NewId(), "Home / Utilities / Water");
    private static readonly LineOption Groceries = new(LineId.NewId(), "Home / Food / Groceries");
    private static readonly CategoryOption Food = new(CategoryId.NewId(), "Home / Food");
    private static readonly CategoryOption School = new(CategoryId.NewId(), "School");

    private static readonly ReceiptLine[] Items =
    [
        new("Bread", Zar(19.90m)),
        new("Exercise book", Zar(12m)),
        new("Mystery item", Zar(5m))
    ];

    private readonly StubLlamaServer _llama = new();

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    [Test]
    public async Task ItemsAreMappedOntoLinesAndCategories()
    {
        _llama.Reply = """
            { "items": [
                { "item": 1, "line": "L2", "category": "none" },
                { "item": 2, "line": "unsorted", "category": "C2" },
                { "item": 3, "line": "unsorted", "category": "none" } ] }
            """;
        using IHost host = BuildHost();

        IReadOnlyList<ItemPlacement> placements = await MapAsync(host, "Corner shop");
        JsonObject body = _llama.Requests.Single().Body;
        string prompt = body["messages"]!.AsArray().Single()!["content"]!.GetValue<string>();
        JsonNode schema = body["response_format"]!["json_schema"]!["schema"]!["properties"]!["items"]!["items"]!["properties"]!;

        ItShouldPlaceEachItem();
        ItShouldOfferTheLinesAndCategoriesByKeyWithTheirPaths();
        ItShouldSendTheDescriptionsAndMerchantButNotTheAmounts();
        ItShouldLimitTheAnswersToTheKeysOffered();

        void ItShouldPlaceEachItem() => placements.ShouldBe(
            [new ItemPlacement(Groceries.Id, null), new ItemPlacement(null, School.Id), ItemPlacement.Unsorted]);

        void ItShouldOfferTheLinesAndCategoriesByKeyWithTheirPaths() => prompt.ShouldSatisfyAllConditions(
            p => p.ShouldContain("L1: Home / Utilities / Water"),
            p => p.ShouldContain("L2: Home / Food / Groceries"),
            p => p.ShouldContain("C1: Home / Food"),
            p => p.ShouldContain("C2: School"));

        void ItShouldSendTheDescriptionsAndMerchantButNotTheAmounts() => prompt.ShouldSatisfyAllConditions(
            p => p.ShouldContain("Slip from Corner shop"),
            p => p.ShouldContain("1: Bread"),
            p => p.ShouldNotContain("19.9"),
            p => p.ShouldNotContain(Water.Id.Value.ToString()));

        void ItShouldLimitTheAnswersToTheKeysOffered() => schema.ShouldSatisfyAllConditions(
            s => s["line"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["L1", "L2", "unsorted"]),
            s => s["category"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ShouldBe(["C1", "C2", "none"]));
    }

    [Test]
    public async Task AnswersThatWereNotOfferedAreUnsorted()
    {
        _llama.Reply = """
            { "items": [
                { "item": 1, "line": "L9", "category": "none" },
                { "item": 2, "line": "L1", "category": "none" },
                { "item": 2, "line": "L2", "category": "none" },
                { "item": 7, "line": "L2", "category": "none" } ] }
            """;
        using IHost host = BuildHost();

        IReadOnlyList<ItemPlacement> placements = await MapAsync(host, null);

        ItShouldTakeOnlyTheFirstValidAnswerPerItem();

        void ItShouldTakeOnlyTheFirstValidAnswerPerItem() => placements.ShouldBe(
            [ItemPlacement.Unsorted, new ItemPlacement(Water.Id, null), ItemPlacement.Unsorted]);
    }

    [Test]
    [Arguments("Sorry, I cannot do that.")]
    [Arguments("[]")]
    [Arguments("{ \"items\": \"none\" }")]
    [Arguments("")]
    public async Task AReplyThatIsNotTheJsonAskedForLeavesEveryItemUnsorted(string reply)
    {
        _llama.Reply = reply;
        using IHost host = BuildHost();

        IReadOnlyList<ItemPlacement> placements = await MapAsync(host, null);

        ItShouldLeaveEveryItemUnsorted();

        void ItShouldLeaveEveryItemUnsorted() =>
            placements.ShouldBe([ItemPlacement.Unsorted, ItemPlacement.Unsorted, ItemPlacement.Unsorted]);
    }

    [Test]
    public async Task NothingIsAskedWhenThereIsNothingToChooseFrom()
    {
        using IHost host = BuildHost();
        using IServiceScope scope = host.Services.CreateScope();

        IReadOnlyList<ItemPlacement> placements = await scope.ServiceProvider.GetRequiredService<IReceiptItemMapper>()
            .MapAsync(null, Items, [], []);

        ItShouldNotCallTheModel();
        ItShouldLeaveEveryItemUnsorted();

        void ItShouldNotCallTheModel() => _llama.Requests.ShouldBeEmpty();

        void ItShouldLeaveEveryItemUnsorted() => placements.Count(p => p == ItemPlacement.Unsorted).ShouldBe(3);
    }

    [Test]
    public async Task TheModelIsDown()
    {
        _llama.FailWith = HttpStatusCode.ServiceUnavailable;
        using IHost host = BuildHost();

        Exception? exception = await Catch.ExceptionAsync(() => MapAsync(host, null));

        ItShouldSurfaceTheFailure();

        void ItShouldSurfaceTheFailure() => exception.ShouldNotBeNull();
    }

    private async Task<IReadOnlyList<ItemPlacement>> MapAsync(IHost host, string? merchant)
    {
        using IServiceScope scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IReceiptItemMapper>()
            .MapAsync(merchant, Items, [Water, Groceries], [Food, School]);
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
