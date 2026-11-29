using System.Net;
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

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(completion.ToJsonString(), Encoding.UTF8, "application/json")
        };
    }
}
