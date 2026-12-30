using Menlo.AI.Extensions;
using Menlo.AI.Interfaces;
using Menlo.AI.Services;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json.Nodes;

namespace Menlo.AI.Tests.Services;

public sealed class ReceiptReaderTests
{
    // Not real JPEGs: the stub server never looks inside the images.
    private static readonly byte[] PageOne = [0xFF, 0xD8, 0xFF, 0xE0, 0x01];
    private static readonly byte[] PageTwo = [0xFF, 0xD8, 0xFF, 0xE0, 0x02];

    private readonly StubLlamaServer _llama = new();

    [Test]
    public async Task ASlipOfTwoPhotosIsRead()
    {
        _llama.Reply = """
            {
              "total": 123.45, "date": "2026-11-27", "merchant": "Checkers Hyper", "isRefund": false,
              "lines": [ { "description": "Milk 2L", "amount": 32.99 }, { "description": null, "amount": 5 } ],
              "unreadLines": 2, "sawMoreThanOneTotal": true
            }
            """;
        List<string> events = [];
        using IHost host = BuildHost();

        ReceiptReading reading = await ReadAsync(host, [PageOne, PageTwo], _ =>
        {
            events.Add($"started after {_llama.Requests.Count} requests");
            return Task.CompletedTask;
        });
        JsonObject body = _llama.Requests.Single().Body;
        JsonArray parts = body["messages"]!.AsArray().Single()!["content"]!.AsArray();

        ItShouldSendEveryPhotoAsPagesOfOneMessage();
        ItShouldAskForTheJsonSchema();
        ItShouldSayWhenItStartsBeforeAskingTheModel();
        ItShouldKeepWhatWasRead();

        void ItShouldSendEveryPhotoAsPagesOfOneMessage() => parts.ShouldSatisfyAllConditions(
            () => parts.Count.ShouldBe(3),
            () => parts[0]!["text"]!.GetValue<string>().ShouldBe(ReceiptReader.Prompt),
            () => parts[1]!["image_url"]!["url"]!.GetValue<string>()
                .ShouldBe($"data:image/jpeg;base64,{Convert.ToBase64String(PageOne)}"),
            () => parts[2]!["image_url"]!["url"]!.GetValue<string>()
                .ShouldBe($"data:image/jpeg;base64,{Convert.ToBase64String(PageTwo)}"));

        void ItShouldAskForTheJsonSchema() => body["response_format"]!.ShouldSatisfyAllConditions(
            format => format["type"]!.GetValue<string>().ShouldBe("json_schema"),
            format => format["json_schema"]!["name"]!.GetValue<string>().ShouldBe(ReceiptReader.SchemaName),
            format => format["json_schema"]!["schema"]!["required"]!.AsArray().Count.ShouldBe(8));

        void ItShouldSayWhenItStartsBeforeAskingTheModel() => events.ShouldBe(["started after 0 requests"]);

        void ItShouldKeepWhatWasRead() => reading.ShouldSatisfyAllConditions(
            r => r.Total.ShouldBe(Zar(123.45m)),
            r => r.Date.ShouldBe(new DateOnly(2026, 11, 27)),
            r => r.Merchant.ShouldBe("Checkers Hyper"),
            r => r.IsRefund.ShouldBe(false),
            r => r.Lines.ShouldBe([new ReceiptLine("Milk 2L", Zar(32.99m)), new ReceiptLine(null, Zar(5m))]),
            r => r.UnreadLines.ShouldBe(2),
            r => r.SawMoreThanOneTotal.ShouldBe(true));
    }

    [Test]
    public async Task EveryFieldIsEmpty()
    {
        _llama.Reply = """
            { "total": null, "date": null, "merchant": null, "isRefund": null, "lines": [], "unreadLines": 4, "sawMoreThanOneTotal": null }
            """;
        using IHost host = BuildHost();

        ReceiptReading reading = await ReadAsync(host, [PageOne]);

        ItShouldHoldNothingToCheck();
        ItShouldStillCountTheLinesItCouldNotRead();

        void ItShouldHoldNothingToCheck() => reading.HasAnythingUsable.ShouldBeFalse();

        void ItShouldStillCountTheLinesItCouldNotRead() => reading.UnreadLines.ShouldBe(4);
    }

    [Test]
    [Arguments("")]
    [Arguments("I could not read this slip.")]
    [Arguments("[1, 2]")]
    [Arguments("{\"total\": ")]
    public async Task TheReplyIsNotTheJsonAsked(string reply)
    {
        _llama.Reply = reply;
        using IHost host = BuildHost();

        ReceiptReading reading = await ReadAsync(host, [PageOne]);

        ItShouldReadAsEmpty();

        void ItShouldReadAsEmpty() => reading.ShouldBe(ReceiptReading.Empty);
    }

    [Test]
    public void AFieldHasTheWrongType()
    {
        ReceiptReading reading = ReceiptReader.Parse("""
            { "total": "lots", "date": "27 Nov", "merchant": 7, "isRefund": "yes",
              "lines": [ "bread", { "description": "Bread", "amount": "cheap" }, { "description": " ", "amount": null } ],
              "unreadLines": -1, "sawMoreThanOneTotal": null }
            """);

        ItShouldLeaveJustThoseFieldsEmpty();

        void ItShouldLeaveJustThoseFieldsEmpty() => reading.ShouldSatisfyAllConditions(
            r => r.Total.ShouldBeNull(),
            r => r.Date.ShouldBeNull(),
            r => r.Merchant.ShouldBeNull(),
            r => r.IsRefund.ShouldBeNull(),
            r => r.Lines.ShouldBe([new ReceiptLine("Bread", null)]),
            r => r.UnreadLines.ShouldBeNull(),
            r => r.SawMoreThanOneTotal.ShouldBeNull());
    }

    [Test]
    public void DiscountsAreRead()
    {
        ReceiptReading reading = ReceiptReader.Parse("""
            { "total": 85, "lines": [
                { "description": "Coffee", "amount": 90, "discount": 20 },
                { "description": "Onions", "amount": 30, "discount": 0 } ],
              "discounts": [ { "text": "Loyalty", "amount": -10 }, { "text": null, "amount": 5 }, { "text": "You saved", "amount": null } ] }
            """);

        ItShouldKeepEachDiscountWhereItBelongsAsAPositiveAmount();

        void ItShouldKeepEachDiscountWhereItBelongsAsAPositiveAmount()
        {
            reading.Lines.ShouldBe([new ReceiptLine("Coffee", Zar(90m), Zar(20m)), new ReceiptLine("Onions", Zar(30m))]);
            reading.Discounts.ShouldBe([new ReceiptDiscount("Loyalty", Zar(10m)), new ReceiptDiscount(null, Zar(5m))]);
        }
    }

    [Test]
    public void DiscountsThatWereAlreadyInThePricesAreDropped()
    {
        ReceiptReading reading = ReceiptReader.Parse("""
            { "total": 70, "lines": [ { "description": "Coffee", "amount": 70, "discount": 20 } ],
              "discounts": [ { "text": "Loyalty", "amount": 15 } ] }
            """);

        reading.Lines.ShouldBe([new ReceiptLine("Coffee", Zar(70m))]);
        reading.Discounts.ShouldBeEmpty();
    }

    [Test]
    [Arguments("""{ "description": "Bread", "amount": 20 }""", "null")]
    [Arguments("""{ "description": "Bread", "amount": 20, "discount": "some" }""", "\"none\"")]
    [Arguments("""{ "description": "Bread", "amount": 20, "discount": null }""", """[ "Loyalty", { "text": "Loyalty", "amount": "ten" } ]""")]
    public void ThereAreNoDiscountsOrTheyHaveTheWrongType(string line, string discounts)
    {
        ReceiptReading reading = ReceiptReader.Parse($$"""{ "total": 20, "lines": [ {{line}} ], "discounts": {{discounts}} }""");

        reading.Lines.ShouldBe([new ReceiptLine("Bread", Zar(20m))]);
        reading.Discounts.ShouldBeEmpty();
    }

    [Test]
    public async Task ThereAreNoPhotos()
    {
        using IHost host = BuildHost();

        Exception? exception = await Catch.ExceptionAsync(() => ReadAsync(host, []));

        ItShouldBeRefused();
        ItShouldNotAskTheModel();

        void ItShouldBeRefused() => exception.ShouldBeOfType<ArgumentException>().ParamName.ShouldBe("photos");

        void ItShouldNotAskTheModel() => _llama.Requests.ShouldBeEmpty();
    }

    [Test]
    public async Task TheModelServerIsDown()
    {
        _llama.FailWith = HttpStatusCode.ServiceUnavailable;
        using IHost host = BuildHost();

        Exception? exception = await Catch.ExceptionAsync(() => ReadAsync(host, [PageOne]));

        ItShouldSurfaceTheFailure();

        void ItShouldSurfaceTheFailure() => exception.ShouldNotBeNull().ShouldNotBeOfType<ArgumentException>();
    }

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    private IHost BuildHost()
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Menlo:AI:Endpoint"] = "http://llama.test/v1" });
        builder.AddMenloAi();
        builder.Services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(_llama)));
        return builder.Build();
    }

    private static async Task<ReceiptReading> ReadAsync(
        IHost host, IReadOnlyList<byte[]> photos, Func<CancellationToken, Task>? started = null)
    {
        using IServiceScope scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IReceiptReader>().ReadAsync(photos, started);
    }
}
