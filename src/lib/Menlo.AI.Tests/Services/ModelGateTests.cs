using Menlo.AI.Configuration;
using Menlo.AI.Services;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Menlo.AI.Tests.Services;

public sealed class ModelGateTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(150);

    // Not a real JPEG: the substitute model never looks inside the image.
    private static readonly byte[] Image = [0xFF, 0xD8, 0xFF, 0xE0, 0x01];

    [Test]
    public async Task TwoCallsAskForTheModelAtOnce()
    {
        ModelGate gate = new();
        IDisposable first = await gate.EnterAsync();

        Task<IDisposable> second = gate.EnterAsync();
        await Task.Delay(Short);
        bool waitedWhileTheFirstHeldIt = !second.IsCompleted;
        first.Dispose();
        using IDisposable lease = await second.WaitAsync(TimeSpan.FromSeconds(5));

        ItShouldMakeTheSecondWait();

        void ItShouldMakeTheSecondWait() => waitedWhileTheFirstHeldIt.ShouldBeTrue();
    }

    [Test]
    public async Task ALeaseIsDisposedTwice()
    {
        ModelGate gate = new();
        IDisposable first = await gate.EnterAsync();
        first.Dispose();
        first.Dispose();

        using IDisposable second = await gate.EnterAsync();
        Task<IDisposable> third = gate.EnterAsync();
        await Task.Delay(Short);

        ItShouldStillLetOnlyOneThrough();

        void ItShouldStillLetOnlyOneThrough() => third.IsCompleted.ShouldBeFalse();
    }

    [Test]
    public async Task ACallerGivesUpWhileWaiting()
    {
        ModelGate gate = new();
        IDisposable first = await gate.EnterAsync();
        using CancellationTokenSource caller = new(Short);

        Exception? exception = await Catch.ExceptionAsync(() => gate.EnterAsync(caller.Token));
        first.Dispose();
        using IDisposable next = await gate.EnterAsync().WaitAsync(TimeSpan.FromSeconds(5));

        ItShouldStopWaiting();
        ItShouldLeaveTheGateWorking();

        void ItShouldStopWaiting() => exception.ShouldBeAssignableTo<OperationCanceledException>();

        void ItShouldLeaveTheGateWorking() => next.ShouldNotBeNull();
    }

    [Test]
    public async Task TheVisionTimeoutStartsOnceTheCallIsThroughTheGate()
    {
        ModelGate gate = new();
        IChatClient hangingModel = Substitute.For<IChatClient>();
        hangingModel
            .GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
                return new ChatResponse();
            });
        VisionService vision = new(
            NullLogger<VisionService>.Instance,
            hangingModel.AsAIAgent(),
            Options.Create(new AiSettings { Endpoint = new Uri("http://llama.test/v1"), VisionTimeout = Short }),
            gate);
        List<string> events = [];
        IDisposable other = await gate.EnterAsync();

        Task<string> read = vision.AnalyzeImagesAsync(
            [Image], "image/jpeg", "Read it", started: _ =>
            {
                events.Add("started");
                return Task.CompletedTask;
            });
        await Task.Delay(Short * 3);
        bool stillWaiting = !read.IsCompleted;
        bool startedWhileWaiting = events.Count > 0;
        other.Dispose();
        Exception? exception = await Catch.ExceptionAsync(() => read.WaitAsync(TimeSpan.FromSeconds(5)));

        ItShouldNotTimeOutWhileWaitingForTheModel();
        ItShouldNotStartUntilTheModelIsFree();
        ItShouldTimeOutOnceItHasTheModel();
        ItShouldFreeTheModelAfterwards();

        void ItShouldNotTimeOutWhileWaitingForTheModel() => stillWaiting.ShouldBeTrue();

        void ItShouldNotStartUntilTheModelIsFree() => startedWhileWaiting.ShouldBeFalse();

        void ItShouldTimeOutOnceItHasTheModel() => exception.ShouldBeOfType<TimeoutException>();

        void ItShouldFreeTheModelAfterwards() =>
            gate.EnterAsync().WaitAsync(TimeSpan.FromSeconds(5)).Result.Dispose();
    }

    [Test]
    public async Task TwoQuestionsAreAskedAtOnce()
    {
        ModelGate gate = new();
        int running = 0;
        int mostRunningAtOnce = 0;
        IChatClient model = Substitute.For<IChatClient>();
        model
            .GetResponseAsync(Arg.Any<IEnumerable<ChatMessage>>(), Arg.Any<ChatOptions?>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                int now = Interlocked.Increment(ref running);
                mostRunningAtOnce = Math.Max(mostRunningAtOnce, now);
                await Task.Delay(50);
                Interlocked.Decrement(ref running);
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok"));
            });
        AiSettings settings = new() { Endpoint = new Uri("http://llama.test/v1") };
        ChatService chat = new(model.AsAIAgent(), Options.Create(settings), gate);
        VisionService vision = new(NullLogger<VisionService>.Instance, model.AsAIAgent(), Options.Create(settings), gate);

        await Task.WhenAll(
            chat.GetResponseAsync("one"),
            vision.ExtractTextAsync(Image, "image/jpeg"),
            chat.GetResponseAsync("two"),
            vision.AnalyzeImageAsync(Image, "image/jpeg", "three"));

        ItShouldRunOneAtATime();

        void ItShouldRunOneAtATime() => mostRunningAtOnce.ShouldBe(1);
    }
}
