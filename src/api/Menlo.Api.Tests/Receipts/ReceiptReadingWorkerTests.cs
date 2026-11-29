using Menlo.AI.Interfaces;
using Menlo.Api.Receipts;
using Menlo.Api.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace Menlo.Api.Tests.Receipts;

/// <summary>
/// The reading worker against PostgreSQL, with the model server stubbed: the real worker, reader, gate and vision
/// service run, and only the HTTP call to llama-server is replaced.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Receipts")]
public sealed class ReceiptReadingWorkerTests(PostgresApiFixture fixture)
{
    private const string Receipts = "/api/budgets/2026/receipts";

    private const string Slip = """
        { "total": 89.90, "date": "2026-11-27", "merchant": "Pick n Pay",
          "isRefund": false, "lines": [ { "description": "Bread", "amount": 19.90 } ],
          "unreadLines": 1, "sawMoreThanOneTotal": false }
        """;

    private const string Nothing = """
        { "total": null, "date": null, "merchant": null, "isRefund": null, "lines": [], "unreadLines": null, "sawMoreThanOneTotal": null }
        """;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken CancellationToken => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AWaitingReceiptIsRead()
    {
        ScriptedModel model = new(_ => ScriptedModel.Says(Slip));
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);

        ReceiptDto sent = await SendAsync(client, TestPhotos.Jpeg(), TestPhotos.Png());
        ReceiptDto read = await WaitForStatusAsync(client, sent.Id, "ReadyToCheck");
        JsonObject body = model.Requests.Single();
        JsonArray parts = body["messages"]!.AsArray().Single()!["content"]!.AsArray();

        ItShouldKeepWhatWasRead();
        ItShouldSendBothPhotosInOneCall();
        ItShouldNotCountAnAttempt();

        void ItShouldKeepWhatWasRead() => read.Reading.ShouldNotBeNull().ShouldSatisfyAllConditions(
            r => r.Total.ShouldBe(new ReceiptMoneyDto(89.90m, "ZAR")),
            r => r.Date.ShouldBe(new DateOnly(2026, 11, 27)),
            r => r.Merchant.ShouldBe("Pick n Pay"),
            r => r.Lines.ShouldBe([new ReceiptLineDto("Bread", new ReceiptMoneyDto(19.90m, "ZAR"))]),
            r => r.UnreadLines.ShouldBe(1));

        void ItShouldSendBothPhotosInOneCall() =>
            parts.Count(part => part!["type"]!.GetValue<string>() == "image_url").ShouldBe(2);

        void ItShouldNotCountAnAttempt() => read.Attempts.ShouldBe(0);
    }

    [Test]
    public async Task ReceiptsAreReadOldestFirst()
    {
        TaskCompletionSource firstCallHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseFirstCall = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedModel model = new(async call =>
        {
            if (call == 1)
            {
                firstCallHeld.SetResult();
                await releaseFirstCall.Task;
            }

            return await ScriptedModel.Says($$"""{ "total": {{call}}, "date": null, "merchant": "Call {{call}}", "isRefund": null, "lines": [], "unreadLines": null, "sawMoreThanOneTotal": null }""");
        });
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);

        ReceiptDto first = await SendAsync(client, TestPhotos.Jpeg());
        await firstCallHeld.Task.WaitAsync(Patience, CancellationToken);
        ReceiptDto whileReadingFirst = await GetAsync(client, first.Id);
        ReceiptDto second = await SendAsync(client, TestPhotos.Jpeg());
        ReceiptDto third = await SendAsync(client, TestPhotos.Jpeg());
        ReceiptDto stillWaiting = await GetAsync(client, third.Id);
        releaseFirstCall.SetResult();
        ReceiptDto[] read =
        [
            await WaitForStatusAsync(client, first.Id, "ReadyToCheck"),
            await WaitForStatusAsync(client, second.Id, "ReadyToCheck"),
            await WaitForStatusAsync(client, third.Id, "ReadyToCheck")
        ];

        ItShouldShowReadingOnceItIsThroughTheGate();
        ItShouldLeaveTheOthersWaiting();
        ItShouldReadTheOldestFirst();

        void ItShouldShowReadingOnceItIsThroughTheGate() => whileReadingFirst.Status.ShouldBe("Reading");

        void ItShouldLeaveTheOthersWaiting() => stillWaiting.Status.ShouldBe("Waiting");

        void ItShouldReadTheOldestFirst() =>
            read.Select(r => r.Reading!.Merchant).ShouldBe(["Call 1", "Call 2", "Call 3"]);
    }

    [Test]
    public async Task AReceiptStaysWaitingWhileTheModelIsBusyWithSomethingElse()
    {
        ScriptedModel model = new(_ => ScriptedModel.Says(Slip));
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);
        IModelGate gate = factory.Services.GetRequiredService<IModelGate>();

        IDisposable busy = await gate.EnterAsync(CancellationToken);
        ReceiptDto sent = await SendAsync(client, TestPhotos.Jpeg());
        await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken);
        ReceiptDto whileBusy = await GetAsync(client, sent.Id);
        int callsWhileBusy = model.Requests.Count;
        busy.Dispose();
        ReceiptDto read = await WaitForStatusAsync(client, sent.Id, "ReadyToCheck");

        ItShouldNotShowReadingWhileItIsReallyWaiting();
        ItShouldNotCallTheModel();
        ItShouldReadItOnceTheModelIsFree();

        void ItShouldNotShowReadingWhileItIsReallyWaiting() => whileBusy.Status.ShouldBe("Waiting");

        void ItShouldNotCallTheModel() => callsWhileBusy.ShouldBe(0);

        void ItShouldReadItOnceTheModelIsFree() => read.Reading.ShouldNotBeNull();
    }

    [Test]
    public async Task TheModelIsDownAndThenBack()
    {
        bool modelIsUp = false;
        ScriptedModel model = new(_ => modelIsUp
            ? ScriptedModel.Says(Slip)
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);

        ReceiptDto sent = await SendAsync(client, TestPhotos.Jpeg());
        await WaitUntilAsync(() => model.Requests.Count >= 2);
        ReceiptDto whileDown = await GetAsync(client, sent.Id);
        modelIsUp = true;
        ReceiptDto read = await WaitForStatusAsync(client, sent.Id, "ReadyToCheck");

        ItShouldTryAgainAndKeepWaiting();
        ItShouldNotCountTheFailedReadsAsAttempts();
        ItShouldReadItOnceTheModelIsBack();

        void ItShouldTryAgainAndKeepWaiting() => whileDown.Status.ShouldBeOneOf("Waiting", "Reading");

        void ItShouldNotCountTheFailedReadsAsAttempts() => read.Attempts.ShouldBe(0);

        void ItShouldReadItOnceTheModelIsBack() => read.Reading.ShouldNotBeNull().Merchant.ShouldBe("Pick n Pay");
    }

    [Test]
    public async Task TheReadRunsOutOfTimeOnce()
    {
        ScriptedModel model = new(async (call, cancellationToken) =>
        {
            if (call == 1)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return ScriptedModel.Says(Slip).Result;
        });
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);

        ReceiptDto sent = await SendAsync(client, TestPhotos.Jpeg());
        ReceiptDto read = await WaitForStatusAsync(client, sent.Id, "ReadyToCheck");

        ItShouldTryTheReadAgain();
        ItShouldCountTheTimeout();

        void ItShouldTryTheReadAgain() => model.Requests.Count.ShouldBe(2);

        void ItShouldCountTheTimeout() => read.Attempts.ShouldBe(1);
    }

    [Test]
    public async Task TheReadRunsOutOfTimeTwice()
    {
        ScriptedModel model = new(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return ScriptedModel.Says(Slip).Result;
        });
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);

        ReceiptDto sent = await SendAsync(client, TestPhotos.Jpeg());
        ReceiptDto couldntRead = await WaitForStatusAsync(client, sent.Id, "CouldntRead");
        await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken);
        ReceiptDto later = await GetAsync(client, sent.Id);

        ItShouldGiveUpAfterTheSecondTimeout();
        ItShouldNotTryAgain();

        void ItShouldGiveUpAfterTheSecondTimeout() => couldntRead.ShouldSatisfyAllConditions(
            r => r.Attempts.ShouldBe(2),
            r => r.Reading.ShouldBeNull());

        void ItShouldNotTryAgain() => ((later.Status, model.Requests.Count)).ShouldBe(("CouldntRead", 2));
    }

    [Test]
    public async Task NothingUsableIsRead()
    {
        ScriptedModel model = new(_ => ScriptedModel.Says(Nothing));
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);

        ReceiptDto sent = await SendAsync(client, TestPhotos.Jpeg());
        ReceiptDto couldntRead = await WaitForStatusAsync(client, sent.Id, "CouldntRead");

        ItShouldNotRetry();
        ItShouldKeepWhatWasRead();

        void ItShouldNotRetry() => model.Requests.Count.ShouldBe(1);

        void ItShouldKeepWhatWasRead() => couldntRead.ShouldSatisfyAllConditions(
            r => r.Attempts.ShouldBe(0),
            r => r.Reading.ShouldNotBeNull().Total.ShouldBeNull());
    }

    [Test]
    public async Task TheReplyIsNotJson()
    {
        ScriptedModel model = new(_ => ScriptedModel.Says("Sorry, I cannot read that."));
        await using TestWebApplicationFactory factory = CreateFactory(model);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);

        ReceiptDto sent = await SendAsync(client, TestPhotos.Jpeg());
        ReceiptDto couldntRead = await WaitForStatusAsync(client, sent.Id, "CouldntRead");

        ItShouldCountAsNothingUsable();

        void ItShouldCountAsNothingUsable() => couldntRead.Attempts.ShouldBe(0);
    }

    [Test]
    public async Task MenloRestartsWithReceiptsWaitingAndReading()
    {
        // Sent while no worker runs, as if Menlo stopped before it got to them
        ReceiptDto waiting;
        ReceiptDto interrupted;
        await using (TestWebApplicationFactory before = CreateFactory(model: null, runWorker: false))
        {
            using HttpClient client = await before.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);
            interrupted = await SendAsync(client, TestPhotos.Jpeg());
            waiting = await SendAsync(client, TestPhotos.Jpeg());
            await SetStatusAsync(interrupted.Id, "Reading");
        }

        ScriptedModel model = new(_ => ScriptedModel.Says(Slip));
        await using TestWebApplicationFactory after = CreateFactory(model, keepReceipts: true);
        using HttpClient restarted = await after.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);
        ReceiptDto readInterrupted = await WaitForStatusAsync(restarted, interrupted.Id, "ReadyToCheck");
        ReceiptDto readWaiting = await WaitForStatusAsync(restarted, waiting.Id, "ReadyToCheck");

        ItShouldReadTheOneLeftReading();
        ItShouldReadTheOneThatWasWaiting();
        ItShouldNotCountTheInterruptedReadAsAnAttempt();

        void ItShouldReadTheOneLeftReading() => readInterrupted.Reading.ShouldNotBeNull();

        void ItShouldReadTheOneThatWasWaiting() => readWaiting.Reading.ShouldNotBeNull();

        void ItShouldNotCountTheInterruptedReadAsAnAttempt() => readInterrupted.Attempts.ShouldBe(0);
    }

    [Test]
    public async Task TheBudgetFeatureIsOff()
    {
        ReceiptDto waiting;
        await using (TestWebApplicationFactory on = CreateFactory(model: null, runWorker: false))
        {
            using HttpClient client = await on.CreateAntiforgeryClientAsync(cancellationToken: CancellationToken);
            waiting = await SendAsync(client, TestPhotos.Jpeg());
        }

        ScriptedModel model = new(_ => ScriptedModel.Says(Slip));
        await using (TestWebApplicationFactory off = CreateFactory(model, budgetEnabled: false, keepReceipts: true))
        {
            _ = off.Server;
            await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken);
        }

        ReceiptStatusRow row = await ReadRowAsync(waiting.Id);

        ItShouldNotCallTheModel();
        ItShouldLeaveTheReceiptWaiting();

        void ItShouldNotCallTheModel() => model.Requests.ShouldBeEmpty();

        void ItShouldLeaveTheReceiptWaiting() => row.ShouldBe(new ReceiptStatusRow("Waiting", 0));
    }

    private static async Task<ReceiptDto> SendAsync(HttpClient client, params byte[][] photos)
    {
        MultipartFormDataContent form = [];
        for (int index = 0; index < photos.Length; index++)
        {
            ByteArrayContent photo = new(photos[index]);
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(photo, "photos", $"photo-{index + 1}.jpg");
        }

        HttpResponseMessage response = await client.PostAsync(Receipts, form, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<ReceiptDto>(CancellationToken))!;
    }

    private static async Task<ReceiptDto> GetAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<ReceiptDto>($"{Receipts}/{id}", CancellationToken))!;

    private static async Task<ReceiptDto> WaitForStatusAsync(HttpClient client, Guid id, string status)
    {
        ReceiptDto? receipt = null;
        await WaitUntilAsync(async () =>
        {
            receipt = await GetAsync(client, id);
            return receipt.Status == status;
        }, $"receipt {id} to reach {status}, last seen {receipt?.Status}");
        return receipt!;
    }

    private static Task WaitUntilAsync(Func<bool> condition) =>
        WaitUntilAsync(() => Task.FromResult(condition()), "the condition");

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        using CancellationTokenSource giveUp = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        giveUp.CancelAfter(Patience);
        while (!await condition())
        {
            if (giveUp.IsCancellationRequested)
            {
                throw new TimeoutException($"Gave up waiting for {what}.");
            }

            await Task.Delay(25, CancellationToken);
        }
    }

    private async Task SetStatusAsync(Guid id, string status)
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using NpgsqlCommand update = connection.CreateCommand();
        update.CommandText = "UPDATE financial.receipts SET status = @status WHERE id = @id";
        update.Parameters.AddWithValue("status", status);
        update.Parameters.AddWithValue("id", id);
        await update.ExecuteNonQueryAsync(CancellationToken);
    }

    private sealed record ReceiptStatusRow(string Status, int Attempts);

    private async Task<ReceiptStatusRow> ReadRowAsync(Guid id)
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using NpgsqlCommand select = connection.CreateCommand();
        select.CommandText = "SELECT status, attempts FROM financial.receipts WHERE id = @id";
        select.Parameters.AddWithValue("id", id);
        await using NpgsqlDataReader reader = await select.ExecuteReaderAsync(CancellationToken);
        (await reader.ReadAsync(CancellationToken)).ShouldBeTrue();
        return new ReceiptStatusRow(reader.GetString(0), reader.GetInt32(1));
    }

    // An API host on the shared database, with the budget on, the worker running and the model stubbed. The receipts are
    // emptied first (these tests run one at a time), so no test sees another's. Retries and polls are quick so tests are.
    private TestWebApplicationFactory CreateFactory(ScriptedModel? model, bool budgetEnabled = true, bool runWorker = true, bool keepReceipts = false)
    {
        if (!keepReceipts)
        {
            using NpgsqlConnection connection = new(fixture.ConnectionString);
            connection.Open();
            using NpgsqlCommand truncate = connection.CreateCommand();
            truncate.CommandText = "TRUNCATE financial.receipts CASCADE";
            truncate.ExecuteNonQuery();
        }

        return new PostgresTestWebApplicationFactory
        {
            MenloConnectionString = fixture.ConnectionString,
            SkipMigration = true,
            UseRealUserProvisioning = true,
            UserRoles = ["Menlo.User"],
            RunReceiptReadingWorker = runWorker,
            UseMockAiServices = model is null,
            ConfigureTestServices = services =>
            {
                if (model is not null)
                {
                    services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(model)));
                }
            },
            ConfigurationOverrides = new Dictionary<string, string?>
            {
                ["Features:Budget"] = budgetEnabled ? "true" : "false",
                ["Menlo:AI:VisionTimeout"] = "00:00:00.5",
                ["Menlo:Receipts:Reading:PollInterval"] = "00:00:00.05",
                ["Menlo:Receipts:Reading:RetryInterval"] = "00:00:00.2"
            }
        };
    }

    /// <summary>
    /// Stands in for llama-server: numbers each call from 1, records its body, and lets the test decide the answer.
    /// </summary>
    private sealed class ScriptedModel(Func<int, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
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
}
