using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace Menlo.Api.Tests.Tracing;

/// <summary>
/// Records every span (an OpenTelemetry span is a <see cref="Activity"/>) the test session makes, from ASP.NET Core,
/// HttpClient, Npgsql and the test host itself, and writes them to a JSON Lines file at the end of the session. It is
/// off unless <see cref="FileVariable"/> names the file, because recording every span slows the run down.
/// </summary>
public static class TestTracing
{
    public const string FileVariable = "MENLO_TEST_TRACE";

    public static readonly ActivitySource Source = new("Menlo.Tests");

    private static readonly string? FilePath = Environment.GetEnvironmentVariable(FileVariable) is { Length: > 0 } path ? path : null;
    private static readonly ConcurrentQueue<Span> Spans = new();
    private static ActivityListener? _listener;

    [Before(TestSession)]
    public static void Start()
    {
        if (FilePath is null)
        {
            return;
        }

        _listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = Record
        };
        ActivitySource.AddActivityListener(_listener);
    }

    [After(TestSession)]
    public static async Task WriteAsync()
    {
        if (FilePath is null)
        {
            return;
        }

        _listener?.Dispose();
        await using StreamWriter writer = new(FilePath);
        foreach (Span span in Spans)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(span));
        }
    }

    private static void Record(Activity activity)
    {
        string? detail = activity.GetTagItem("db.query.text") as string
            ?? activity.GetTagItem("db.statement") as string
            ?? activity.GetTagItem("url.path") as string
            ?? activity.GetTagItem("http.route") as string;

        Spans.Enqueue(new Span(
            activity.Source.Name,
            activity.DisplayName,
            detail is { Length: > 160 } ? detail[..160] : detail,
            activity.StartTimeUtc,
            activity.Duration.TotalMilliseconds,
            TestContext.Current?.Metadata.TestDetails.TestName,
            activity.TraceId.ToString(),
            activity.SpanId.ToString(),
            activity.ParentSpanId.ToString()));
    }

    private sealed record Span(
        string Source,
        string Name,
        string? Detail,
        DateTime Start,
        double Ms,
        string? Test,
        string Trace,
        string Id,
        string Parent);
}
