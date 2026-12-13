using Menlo.AI.Interfaces;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests;

[ClassDataSource<TestWebApplicationFactory>(Shared = SharedType.PerClass)]
// The shared factory starts its server lazily without a lock, so this class's tests run one at a time.
[NotInParallel(nameof(ApiResponseTests))]
public sealed class ApiResponseTests(TestWebApplicationFactory factory) : TestFixture
{
    [Test]
    public async Task GivenAuthenticatedUser_WhenCheckingAiHealth_ThenResponseHasExpectedStructure()
    {
        HttpClient client = factory.CreateClient();
        HttpResponseMessage response = await client.GetAsync("/api/ai/health", TestContext.Current!.Execution.CancellationToken);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current!.Execution.CancellationToken);

        ItShouldHaveSucceeded(response);
        ItShouldHaveHealthyStatus(body);
        ItShouldHaveAiResponse(body);
    }

    [Test]
    public async Task GivenAiServiceThrows_WhenCheckingAiHealth_ThenReturnsProblemDetails()
    {
        IChatService throwingChatService = Substitute.For<IChatService>();
        throwingChatService
            .GetResponseAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new InvalidOperationException("AI unavailable")));

        using WebApplicationFactory<Program> throwingFactory = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                ServiceDescriptor? existing = services.FirstOrDefault(d => d.ServiceType == typeof(IChatService));
                if (existing is not null) services.Remove(existing);
                services.AddSingleton(throwingChatService);
            }));
        using HttpClient client = throwingFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        HttpResponseMessage response = await client.GetAsync("/api/ai/health", TestContext.Current!.Execution.CancellationToken);

        ItShouldHaveReturnedInternalServerError(response);
        ItShouldHaveProblemDetailsContentType(response);
    }

    [Test]
    public async Task GivenRequestIsAborted_WhenCheckingAiHealth_ThenTheModelCallIsCancelled()
    {
        CancellationToken testToken = TestContext.Current!.Execution.CancellationToken;
        TaskCompletionSource<CancellationToken> modelCallStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> modelCallCancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IChatService hangingChatService = Substitute.For<IChatService>();
        hangingChatService
            .GetResponseAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                CancellationToken token = call.Arg<CancellationToken>();
                token.Register(() => modelCallCancelled.TrySetResult(true));
                modelCallStarted.TrySetResult(token);
                return Task.Delay(Timeout.Infinite, CancellationToken.None).ContinueWith(_ => string.Empty, CancellationToken.None);
            });

        using WebApplicationFactory<Program> hangingFactory = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                ServiceDescriptor? existing = services.FirstOrDefault(d => d.ServiceType == typeof(IChatService));
                if (existing is not null) services.Remove(existing);
                services.AddSingleton(hangingChatService);
            }));
        using HttpClient client = hangingFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        using CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(testToken);

        Task<HttpResponseMessage> request = client.GetAsync("/api/ai/health", abort.Token);
        CancellationToken receivedToken = await modelCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), testToken);
        receivedToken.IsCancellationRequested.ShouldBeFalse();
        await abort.CancelAsync();
        await modelCallCancelled.Task.WaitAsync(TimeSpan.FromSeconds(30), testToken);

        ItShouldHaveCancelledTheModelCall(receivedToken);
        await Should.ThrowAsync<OperationCanceledException>(() => request);
    }

    private static void ItShouldHaveCancelledTheModelCall(CancellationToken receivedToken)
    {
        receivedToken.IsCancellationRequested.ShouldBeTrue();
    }

    private static void ItShouldHaveHealthyStatus(JsonElement body)
    {
        body.GetProperty("status").GetString().ShouldBe("Healthy");
    }

    private static void ItShouldHaveAiResponse(JsonElement body)
    {
        body.GetProperty("response").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    private static void ItShouldHaveReturnedInternalServerError(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    private static void ItShouldHaveProblemDetailsContentType(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

}
