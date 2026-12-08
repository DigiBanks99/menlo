using Menlo.AI.Configuration;
using Menlo.AI.Services;
using Microsoft.Extensions.Options;
using System.Net;

namespace Menlo.AI.Tests.Services;

/// <summary>
/// Whether the model server is there, with the HTTP call stubbed.
/// </summary>
public sealed class ModelProbeTests
{
    private static readonly Uri Endpoint = new("http://llama.test:9931/v1");

    [Test]
    public async Task AServerThatAnswersTheModelsListIsAvailable()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));

        bool available = await ProbeFor(handler, Endpoint).IsAvailableAsync(CancellationToken.None);

        available.ShouldBeTrue();
        handler.Requested.ShouldBe(new Uri("http://llama.test:9931/v1/models"));
    }

    [Test]
    public async Task AServerThatAnswersWithAnErrorIsNotAvailable()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        (await ProbeFor(handler, Endpoint).IsAvailableAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Test]
    public async Task AServerThatCannotBeReachedIsNotAvailable()
    {
        StubHandler handler = new(_ => throw new HttpRequestException("down"));

        (await ProbeFor(handler, Endpoint).IsAvailableAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Test]
    public async Task NoEndpointMeansNoModel()
    {
        StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));

        (await ProbeFor(handler, null).IsAvailableAsync(CancellationToken.None)).ShouldBeFalse();
        handler.Requested.ShouldBeNull();
    }

    private static ModelProbe ProbeFor(StubHandler handler, Uri? endpoint) =>
        new(new StubFactory(handler), Options.Create(new AiSettings { Endpoint = endpoint }));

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
