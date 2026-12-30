using Menlo.Api.Tests.Receipts;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Menlo.Api.Tests.Insights;

/// <summary>
/// Stands in for the model server when it writes the stories of Insights, and records what it was asked. Without a
/// script it writes a text that is right for every story, and notices nothing.
/// </summary>
internal sealed class StoryModel : HttpMessageHandler
{
    public const string GoodTitle = "This is worth a look";

    private readonly Lock _lock = new();
    private readonly List<Asked> _stories = [];
    private readonly List<Asked> _noticing = [];

    /// <summary>What it was asked for each story, second tries included.</summary>
    public IReadOnlyList<Asked> Stories => Copy(_stories);

    /// <summary>What it was asked when it could notice something.</summary>
    public IReadOnlyList<Asked> Noticing => Copy(_noticing);

    /// <summary>Answers the call for a story, given all calls for stories so far.</summary>
    public Func<Asked, int, CancellationToken, Task<string>> Writes { get; set; } = (_, _, _) => Task.FromResult(Text());

    /// <summary>Answers the call that looks for something new.</summary>
    public Func<Asked, string> Notices { get; set; } = _ => """{ "stories": [] }""";

    /// <summary>A story as the model answers with it.</summary>
    public static string Text(
        string title = GoodTitle,
        string sentence = "It is so this year.",
        string meaning = "It changes what is left.",
        string cause = "Prices may be behind it",
        string option = "Looking at it together") =>
        JsonSerializer.Serialize(new { title, sentence, meaning, possible_causes = new[] { cause }, consider = new[] { option } });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = await request.Content!.ReadAsStringAsync(cancellationToken);
        Asked asked = new([.. JsonNode.Parse(body)!["messages"]!.AsArray().Select(message => message!["content"]!.GetValue<string>())]);
        if (body.Contains("insights_noticed", StringComparison.Ordinal))
        {
            Add(_noticing, asked);
            return await ScriptedModel.Says(Notices(asked));
        }

        return await ScriptedModel.Says(await Writes(asked, Add(_stories, asked), cancellationToken));
    }

    private int Add(List<Asked> list, Asked asked)
    {
        lock (_lock)
        {
            list.Add(asked);
            return list.Count;
        }
    }

    private IReadOnlyList<Asked> Copy(List<Asked> list)
    {
        lock (_lock)
        {
            return [.. list];
        }
    }

    /// <summary>The messages of one call.</summary>
    internal sealed record Asked(IReadOnlyList<string> Messages)
    {
        /// <summary>Whether it is told what was wrong with its first text.</summary>
        public bool IsSecondTry => Messages.Count > 1;

        /// <summary>The key of the first fact with some text in it, when it looks for something new.</summary>
        public string KeyOf(string text) => Messages[0].Split('\n').First(line => line.StartsWith('F') && line.Contains(text, StringComparison.Ordinal)).Split(':')[0];
    }
}
