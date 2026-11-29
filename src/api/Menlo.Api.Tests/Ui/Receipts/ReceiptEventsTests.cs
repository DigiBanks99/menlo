using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Ui.Receipts;

/// <summary>
/// The server-sent events stream at <c>/api/receipts/events</c>: what it sends when it opens, when receipts change, and
/// while it is idle.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Receipts")]
public sealed class ReceiptEventsTests(PostgresApiFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static int _lastYear = Random.Shared.Next(5000, 6000);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    // A block of the stream: the lines up to the blank one that ends it
    private static async Task<string[]> ReadBlockAsync(StreamReader stream, CancellationToken cancellationToken)
    {
        List<string> lines = [];
        while (await stream.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0)
            {
                return [.. lines];
            }

            lines.Add(line);
        }

        throw new EndOfStreamException("The stream ended.");
    }

    // The data of the event with that name, reading on until it arrives
    private static async Task<string> ReadEventAsync(StreamReader stream, string name, CancellationToken cancellationToken)
    {
        while (true)
        {
            string[] block = await ReadBlockAsync(stream, cancellationToken);
            if (block.Contains($"event: {name}"))
            {
                return string.Join('\n', block.Where(l => l.StartsWith("data: ", StringComparison.Ordinal)).Select(l => l["data: ".Length..]));
            }
        }
    }

    [Test]
    public async Task AnOpenPageIsToldWhatChanged()
    {
        int year = Interlocked.Increment(ref _lastYear);
        await using PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        using CancellationTokenSource giveUp = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        giveUp.CancelAfter(Patience);

        using HttpResponseMessage response = await client.GetAsync("/api/receipts/events", HttpCompletionOption.ResponseHeadersRead, giveUp.Token);
        using StreamReader stream = new(await response.Content.ReadAsStreamAsync(giveUp.Token));
        string openingList = await ReadEventAsync(stream, "receipts", giveUp.Token);
        string openingCount = await ReadEventAsync(stream, "count", giveUp.Token);

        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), giveUp.Token)).EnsureSuccessStatusCode();
        MultipartFormDataContent form = [];
        ByteArrayContent photo = new(TestPhotos.Jpeg());
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "photos", "slip.jpg");
        (await client.PostAsync($"/api/budgets/{year}/receipts", form, giveUp.Token)).EnsureSuccessStatusCode();

        string changedList = await ReadEventAsync(stream, "receipts", giveUp.Token);
        string changedCount = await ReadEventAsync(stream, "count", giveUp.Token);

        ItShouldBeAStreamNothingMayHoldBack();
        ItShouldSendTheCurrentStateWhenItOpens();
        ItShouldSendTheNewStateWhenAReceiptIsSent();

        void ItShouldBeAStreamNothingMayHoldBack() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.OK),
            r => r.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream"),
            r => r.Headers.CacheControl!.NoStore.ShouldBeTrue(),
            r => r.Headers.CacheControl!.NoTransform.ShouldBeTrue(),
            r => r.Headers.GetValues("X-Accel-Buffering").ShouldBe(["no"]),
            r => r.Content.Headers.ContentEncoding.ShouldBeEmpty());

        void ItShouldSendTheCurrentStateWhenItOpens()
        {
            openingList.ShouldContain("No receipts waiting.");
            openingCount.Trim().ShouldBeEmpty();
        }

        void ItShouldSendTheNewStateWhenAReceiptIsSent()
        {
            changedList.ShouldContain("data-status=\"waiting\"");
            changedList.ShouldContain("Waiting");
            changedCount.ShouldContain("1");
            changedCount.ShouldContain("receipt waiting to be checked");
        }
    }

    [Test]
    public async Task AnIdleStreamSendsAHeartbeat()
    {
        await using PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(
            fixture,
            configuration: new Dictionary<string, string?> { ["Menlo:Receipts:Events:Heartbeat"] = "00:00:00.1" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        using CancellationTokenSource giveUp = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        giveUp.CancelAfter(Patience);

        using HttpResponseMessage response = await client.GetAsync("/api/receipts/events", HttpCompletionOption.ResponseHeadersRead, giveUp.Token);
        using StreamReader stream = new(await response.Content.ReadAsStreamAsync(giveUp.Token));
        await ReadEventAsync(stream, "count", giveUp.Token);
        string[] idle = await ReadBlockAsync(stream, giveUp.Token);

        // A comment, which the browser ignores but a proxy sees as traffic
        idle.ShouldBe([": heartbeat"]);
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, budgetEnabled: false);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/receipts/events", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task ASubscriberIsToldOnceHoweverManyChangesCameWhileItWasBusy()
    {
        ReceiptEvents events = new();
        using ReceiptSubscription subscription = events.Subscribe();

        events.Changed();
        events.Changed();
        events.Changed();
        bool first = await subscription.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        bool second = await subscription.WaitAsync(TimeSpan.FromMilliseconds(50), Cancellation);

        first.ShouldBeTrue();
        second.ShouldBeFalse();
    }

    [Test]
    public async Task AStoppedSubscriberIsNotToldAnything()
    {
        ReceiptEvents events = new();
        ReceiptSubscription subscription = events.Subscribe();
        subscription.Dispose();

        events.Changed();

        (await subscription.WaitAsync(TimeSpan.FromMilliseconds(50), Cancellation)).ShouldBeFalse();
    }
}
