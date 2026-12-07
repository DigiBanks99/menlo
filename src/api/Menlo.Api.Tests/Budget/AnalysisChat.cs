using Microsoft.Extensions.AI;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// A fake chat client for the analysis agent: it reads line L1, then its previous years, then the whole year, and then
/// answers with what the script makes of the line key. The proposal agent reads the analysis and then makes the tool call
/// the script gives for the number of tool answers it has had, or says it has nothing to suggest. It counts the calls the
/// agent made to it, and can fail them.
/// </summary>
internal sealed class AnalysisChat(Func<string, string>? answer = null, bool fails = false, Func<int, FunctionCallContent?>? propose = null) : IChatClient
{
    private const string Empty = """{"negativeNets":[],"causes":[],"roomToCut":[]}""";

    private int _calls;
    private readonly List<string> _toolAnswers = [];

    public int Calls => Volatile.Read(ref _calls);

    public string Prompt { get; private set; } = string.Empty;

    public IReadOnlyList<string> ToolAnswers
    {
        get
        {
            lock (_toolAnswers)
            {
                return [.. _toolAnswers];
            }
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        if (fails)
        {
            throw new HttpRequestException("refused");
        }

        ChatMessage[] all = [.. messages];
        Prompt = string.Concat(all.Where(m => m.Role == ChatRole.User).Select(m => m.Text));
        FunctionResultContent[] results = [.. all.SelectMany(m => m.Contents.OfType<FunctionResultContent>())];
        lock (_toolAnswers)
        {
            _toolAnswers.Clear();
            _toolAnswers.AddRange(results.Select(r => r.Result?.ToString() ?? string.Empty));
        }

        // The proposal agent reads the analysis, then makes the calls it is scripted to, then says it is done
        bool proposing = options?.Tools?.OfType<AIFunction>().Any(t => t.Name == "read_analysis") == true;
        FunctionCallContent? next = proposing
            ? results.Length == 0 ? new FunctionCallContent("1", "read_analysis", new Dictionary<string, object?>()) : propose?.Invoke(results.Length)
            : results.Length switch
            {
                0 => new FunctionCallContent("1", "line_over_period", new Dictionary<string, object?> { ["line"] = "L1", ["fromMonth"] = 1, ["toMonth"] = 12 }),
                1 => new FunctionCallContent("2", "previous_years", new Dictionary<string, object?> { ["line"] = "L1" }),
                2 => new FunctionCallContent("3", "whole_year", new Dictionary<string, object?>()),
                _ => null
            };

        return Task.FromResult(new ChatResponse(next is null
            ? new ChatMessage(ChatRole.Assistant, proposing ? "{\"summary\":\"Done.\"}" : answer?.Invoke("L1") ?? Empty)
            : new ChatMessage(ChatRole.Assistant, [next])));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
