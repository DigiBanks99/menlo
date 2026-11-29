using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Menlo.Api.Tests.Receipts;

/// <summary>
/// Stands in for the model server's HTTP API: answers each vision call (a request with photos in it) as the test scripts,
/// and records what was asked. Anything else, such as the health check, gets a plain answer.
/// </summary>
internal sealed class ScriptedModel(Func<int, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    private int _calls;

    public ScriptedModel(Func<int, Task<HttpResponseMessage>> answer)
        : this((call, _) => answer(call))
    {
    }

    public List<JsonObject> Requests { get; } = [];

    public static Task<HttpResponseMessage> Says(string content)
    {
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
                ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content }
            })
        };

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(completion.ToJsonString(), Encoding.UTF8, "application/json")
        });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = await request.Content!.ReadAsStringAsync(cancellationToken);
        if (!body.Contains("image_url", StringComparison.Ordinal))
        {
            // Not a read of photos, such as the health check that sets up an anti-forgery client
            return await Says("AI service is working");
        }

        int call;
        lock (Requests)
        {
            Requests.Add(JsonNode.Parse(body)!.AsObject());
            call = ++_calls;
        }

        return await answer(call, cancellationToken);
    }
}
