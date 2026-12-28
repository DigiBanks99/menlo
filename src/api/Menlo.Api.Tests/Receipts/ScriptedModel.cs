using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Menlo.Api.Tests.Receipts;

/// <summary>
/// Stands in for the model server's HTTP API: answers each vision call (a request with photos in it) as the test scripts,
/// and records what was asked. A call that maps a read slip's items onto lines is answered by <see cref="Maps"/> (or
/// <see cref="MapsCancellably"/>), or places nothing. Anything else, such as the health check, gets a plain answer.
/// </summary>
internal sealed class ScriptedModel(Func<int, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    private int _calls;

    public ScriptedModel(Func<int, Task<HttpResponseMessage>> answer)
        : this((call, _) => answer(call))
    {
    }

    public List<JsonObject> Requests { get; } = [];

    /// <summary>Answers the call that maps a read slip's items onto lines; without it, the model places nothing.</summary>
    public Func<int, Task<HttpResponseMessage>>? Maps { get; init; }

    /// <summary>Like <see cref="Maps"/>, for an answer that waits on the call being cancelled.</summary>
    public Func<int, CancellationToken, Task<HttpResponseMessage>>? MapsCancellably { get; init; }

    /// <summary>Answers the call that suggests lines for a statement's merchants, given its number and prompt; without it, the model is sure of nothing.</summary>
    public Func<int, string, CancellationToken, Task<HttpResponseMessage>>? Suggests { get; init; }

    /// <summary>The prompt of each call that suggested lines for merchants.</summary>
    public List<string> SuggestingPrompts { get; } = [];

    /// <summary>The prompt of each call that mapped items onto lines.</summary>
    public List<string> MappingPrompts { get; } = [];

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
        if (body.Contains("receipt_mapping", StringComparison.Ordinal))
        {
            int mapping;
            lock (MappingPrompts)
            {
                MappingPrompts.Add(JsonNode.Parse(body)!["messages"]!.AsArray().Single()!["content"]!.GetValue<string>());
                mapping = MappingPrompts.Count;
            }

            return MapsCancellably is not null
                ? await MapsCancellably(mapping, cancellationToken)
                : Maps is not null ? await Maps(mapping) : await Says("""{ "items": [] }""");
        }

        if (body.Contains("merchant_mapping", StringComparison.Ordinal))
        {
            string prompt = JsonNode.Parse(body)!["messages"]!.AsArray().Single()!["content"]!.GetValue<string>();
            int suggesting;
            lock (SuggestingPrompts)
            {
                SuggestingPrompts.Add(prompt);
                suggesting = SuggestingPrompts.Count;
            }

            return Suggests is not null ? await Suggests(suggesting, prompt, cancellationToken) : await Says("""{ "merchants": [] }""");
        }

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
