using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Menlo.AI.Tests;

/// <summary>
/// Stands in for llama-server's OpenAI-compatible API: records each request and answers with a fixed chat completion.
/// </summary>
internal sealed class StubLlamaServer : HttpMessageHandler
{
    private const string DefaultReply = "AI service is working";

    public List<(Uri Uri, JsonObject Body)> Requests { get; } = [];

    /// <summary>The <c>Authorization</c> header of each request, in order.</summary>
    public List<string?> Authorizations { get; } = [];

    /// <summary>What the model says in answer to every request.</summary>
    public string Reply { get; set; } = DefaultReply;

    /// <summary>The vectors in answer to a request for embeddings.</summary>
    public float[][] Vectors { get; set; } = [];

    /// <summary>Answer every request with this status instead of a completion, for example to act as an overloaded server.</summary>
    public HttpStatusCode? FailWith { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.RequestUri!, JsonNode.Parse(body)!.AsObject()));
        Authorizations.Add(request.Headers.Authorization?.ToString());

        if (FailWith is { } status)
        {
            return new HttpResponseMessage(status);
        }

        if (request.RequestUri!.AbsolutePath.EndsWith("/embeddings", StringComparison.Ordinal))
        {
            return Json(new JsonObject
            {
                ["object"] = "list",
                ["model"] = "embedder",
                ["data"] = new JsonArray([.. Vectors.Select((vector, index) => new JsonObject
                {
                    ["object"] = "embedding",
                    ["index"] = index,
                    ["embedding"] = Convert.ToBase64String(MemoryMarshal.AsBytes<float>(vector))
                })]),
                ["usage"] = new JsonObject { ["prompt_tokens"] = 1, ["total_tokens"] = 1 }
            });
        }

        JsonObject completion = new()
        {
            ["id"] = "chatcmpl-1",
            ["object"] = "chat.completion",
            ["created"] = 0,
            ["model"] = "qwen3.5-4b",
            ["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["finish_reason"] = "stop",
                ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = Reply }
            })
        };

        return Json(completion);
    }

    private static HttpResponseMessage Json(JsonObject body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
    };
}
