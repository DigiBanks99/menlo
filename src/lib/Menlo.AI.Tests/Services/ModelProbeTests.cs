using Menlo.AI.Configuration;
using Menlo.AI.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;

namespace Menlo.AI.Tests.Services;

/// <summary>
/// Whether the model server is there, with the HTTP call stubbed.
/// </summary>
public sealed class ModelProbeTests
{
    private static readonly Uri Endpoint = new("http://llama.test:9931/v1");

    private readonly RecordingLogger _logger = new();

    [Test]
    public async Task AServerThatAnswersTheModelsListIsAvailable()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));

        bool available = await ProbeFor(handler, Endpoint).IsAvailableAsync(CancellationToken.None);

        available.ShouldBeTrue();
        handler.Requested.ShouldBe(new Uri("http://llama.test:9931/v1/models"));
    }

    [Test]
    public async Task AServerThatNeedsTheKeyIsAvailable()
    {
        StubHandler handler = new(request => new HttpResponseMessage(
            request.Headers.Authorization?.ToString() == "Bearer llama-secret" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized));

        (await ProbeFor(handler, Endpoint, "llama-secret").IsAvailableAsync(CancellationToken.None)).ShouldBeTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments(" ")]
    public async Task NoKeyMeansNoAuthorizationHeader(string? apiKey)
    {
        bool authorized = true;
        StubHandler handler = new(request =>
        {
            authorized = request.Headers.Contains("Authorization");
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        await ProbeFor(handler, Endpoint, apiKey).IsAvailableAsync(CancellationToken.None);

        authorized.ShouldBeFalse();
    }

    [Test]
    public async Task AServerThatRefusesTheKeyIsNotAvailableAndTheLogSaysWhy()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));

        bool available = await ProbeFor(handler, Endpoint, "llama-secret").IsAvailableAsync(CancellationToken.None);

        available.ShouldBeFalse();
        string logged = _logger.Messages.ShouldHaveSingleItem();
        logged.ShouldContain("401");
        logged.ShouldNotContain("llama-secret");
    }

    [Test]
    public async Task AServerThatAnswersWithAnErrorIsNotAvailable()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        (await ProbeFor(handler, Endpoint).IsAvailableAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Test]
    public async Task AServerThatDoesNotAnswerInTimeIsNotAvailableAndTheLogSaysWhy()
    {
        StubHandler handler = new(_ => throw new TaskCanceledException());

        (await ProbeFor(handler, Endpoint).IsAvailableAsync(CancellationToken.None)).ShouldBeFalse();
        _logger.Messages.ShouldHaveSingleItem().ShouldContain("didn't answer within");
    }

    [Test]
    public async Task AServerThatCannotBeReachedIsNotAvailable()
    {
        StubHandler handler = new(_ => throw new HttpRequestException("down"));

        (await ProbeFor(handler, Endpoint).IsAvailableAsync(CancellationToken.None)).ShouldBeFalse();
        _logger.Messages.ShouldHaveSingleItem().ShouldContain("couldn't be reached");
    }

    [Test]
    public async Task NoEndpointMeansNoModel()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));

        (await ProbeFor(handler, null).IsAvailableAsync(CancellationToken.None)).ShouldBeFalse();
        handler.Requested.ShouldBeNull();
    }

    private ModelProbe ProbeFor(StubHandler handler, Uri? endpoint, string? apiKey = null) =>
        new(new StubFactory(handler), Options.Create(new AiSettings { Endpoint = endpoint, ApiKey = apiKey }), _logger);

    private sealed class RecordingLogger : ILogger<ModelProbe>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Uri? Requested { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested = request.RequestUri;
            return Task.FromResult(respond(request));
        }
    }

    private sealed class StubFactory(StubHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
