using Menlo.AI.Extensions;
using Menlo.AI.Interfaces;
using Menlo.Lib.Purchases.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json.Nodes;

namespace Menlo.AI.Tests.Services;

public sealed class EmbedderTests
{
    private readonly StubLlamaServer _llama = new();

    [Test]
    public async Task EveryTextGetsItsVectorFromTheConfiguredModel()
    {
        using IHost host = BuildHost("embeddinggemma-300m");
        _llama.Vectors = [[3f, 4f], [0f, 2f]];

        IReadOnlyList<TextVector> vectors = await EmbedderOf(host).EmbedAsync(["query: uie", "text: onions"]);
        (Uri uri, JsonObject body) = _llama.Requests.ShouldHaveSingleItem();

        uri.ShouldBe(new Uri("http://llama.test/v1/embeddings"));
        body["model"]!.GetValue<string>().ShouldBe("embeddinggemma-300m");
        body["input"]!.AsArray().Select(text => text!.GetValue<string>()).ShouldBe(["query: uie", "text: onions"]);
        vectors.Select(vector => (vector.Text, vector.Model)).ShouldBe([("query: uie", "embeddinggemma-300m"), ("text: onions", "embeddinggemma-300m")]);
        vectors[0].Numbers.ToArray().ShouldBe([0.6f, 0.8f]);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    public async Task WithoutAModelNothingIsAsked(string? model)
    {
        using IHost host = BuildHost(model);
        IEmbedder embedder = EmbedderOf(host);

        embedder.Model.ShouldBeNull();
        await Should.ThrowAsync<InvalidOperationException>(() => embedder.EmbedAsync(["uie"]));
        _llama.Requests.ShouldBeEmpty();
    }

    [Test]
    public async Task AServerThatFailsIsAskedOnceAndLetsTheNextCallThrough()
    {
        using IHost host = BuildHost("embeddinggemma-300m");
        IEmbedder embedder = EmbedderOf(host);

        _llama.FailWith = HttpStatusCode.ServiceUnavailable;
        await Should.ThrowAsync<ClientResultException>(() => embedder.EmbedAsync(["uie"]));
        _llama.Requests.Count.ShouldBe(1);
        _llama.FailWith = null;
        await Should.ThrowAsync<InvalidOperationException>(() => embedder.EmbedAsync(["uie"]), "it answered no text");
        _llama.Vectors = [[1f]];

        (await embedder.EmbedAsync(["uie"])).Count.ShouldBe(1);
    }

    private static IEmbedder EmbedderOf(IHost host) => host.Services.CreateScope().ServiceProvider.GetRequiredService<IEmbedder>();

    private IHost BuildHost(string? model)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Menlo:AI:Endpoint"] = "http://llama.test/v1",
            ["Menlo:AI:EmbeddingModel"] = model
        });
        builder.Services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(_llama)));
        builder.AddMenloAi();
        return builder.Build();
    }
}
