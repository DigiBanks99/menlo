using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Tests.Receipts;
using Menlo.Application.Budget;
using Menlo.Application.Receipts;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Receipts;

/// <summary>
/// The page that checks a receipt, against a real PostgreSQL database with the reading worker off: each receipt is put
/// where the worker would have left it. The photos sit beside the payment form, filled in from the read; the fields it
/// couldn't read are marked; Close, Cancel and saving go where they should; and the form answers 422 or warns of a
/// duplicate like the typed payment's.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Receipts")]
public sealed class ReceiptCheckPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private sealed record Shop(int Year, Guid Groceries, Guid Water, Guid Member, PostgresTestWebApplicationFactory Factory, HttpClient Client) : IAsyncDisposable
    {
        public string Page(Guid id) => $"/receipts/{Year}/{id}";

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Factory.DisposeAsync();
        }
    }

    [Test]
    public async Task AReceiptReadyToCheckOpensItsPhotosBesideTheFormFilledInFromTheRead()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 420m, Split(shop.Groceries, 395m)), photos: 2);

        HttpResponseMessage response = await shop.Client.GetAsync(shop.Page(id), Cancellation);
        IHtmlDocument page = await response.DocumentAsync();
        IElement[] splits = [.. page.QuerySelectorAll("[data-testid='budget-payment-split']")];
        IElement photos = page.ByTestId("receipt-photos");
        IElement form = page.ByTestId("budget-payment-form");

        ItShouldBeOk();
        ItShouldShowThePhotosInTheSameSplitAsTheForm();
        ItShouldLinkEachPhotoToItsFullScreenView();
        ItShouldFillInTheFormFromTheRead();
        ItShouldProposeTheSplitsAndLeaveTheShortfallForTheMemberToPlace();
        ItShouldMarkNothingAsCouldntRead();
        ItShouldPutTheRuleMessagesAboveTheSplits();
        ItShouldSaveToTheReceiptsPayment();

        void ItShouldBeOk() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldShowThePhotosInTheSameSplitAsTheForm()
        {
            IElement column = photos.ParentElement!;
            column.ParentElement.ShouldBeSameAs(form.ParentElement);
            column.ParentElement!.ClassList.ShouldContain("mnl-split");
            column.PreviousElementSibling.ShouldBeNull();
            photos.NextElementSibling.ShouldBeSameAs(page.ByTestId("receipt-items"));
        }

        void ItShouldLinkEachPhotoToItsFullScreenView()
        {
            photos.QuerySelectorAll("a.mnl-photos__thumb img").Select(img => img.GetAttribute("src"))
                .ShouldBe([$"/api/budgets/{shop.Year}/receipts/{id}/photos/1", $"/api/budgets/{shop.Year}/receipts/{id}/photos/2"]);
            photos.QuerySelectorAll("a.mnl-photos__thumb").Select(link => link.GetAttribute("href")).ShouldBe(["#receipt-photos-1", "#receipt-photos-2"]);
            photos.QuerySelectorAll(".mnl-photos__full").Select(view => view.Id).ShouldBe(["receipt-photos-1", "receipt-photos-2"]);
        }

        void ItShouldFillInTheFormFromTheRead()
        {
            ((IHtmlSelectElement)page.ByTestId("budget-payment-kind")).Value.ShouldBe("ExpensePayment");
            ((IHtmlInputElement)page.ByTestId("budget-payment-date")).Value.ShouldBe($"{shop.Year}-03-14");
            ((IHtmlInputElement)page.ByTestId("budget-payment-amount")).Value.ShouldBe("420.00");
            ((IHtmlSelectElement)page.ByTestId("budget-payment-member")).Value.ShouldBe(shop.Member.ToString());
            ((IHtmlInputElement)page.ByTestId("budget-payment-note")).Value.ShouldBe("Pick n Pay");
        }

        void ItShouldProposeTheSplitsAndLeaveTheShortfallForTheMemberToPlace()
        {
            splits.Select(split => ((IHtmlSelectElement)split.ByTestId("budget-payment-split-target")).Value)
                .ShouldBe([$"line:{shop.Groceries}", string.Empty]);
            splits.Select(split => ((IHtmlInputElement)split.ByTestId("budget-payment-split-amount")).Value).ShouldBe(["395.00", "25.00"]);
        }

        void ItShouldMarkNothingAsCouldntRead() => form.TextContent.ShouldNotContain("Couldn't read");

        void ItShouldPutTheRuleMessagesAboveTheSplits()
        {
            page.QuerySelectorAll("[data-testid='receipt-check-message']").Select(message => message.TextContent)
                .ShouldBe(["The items add up to R395, the slip says R420", "R25 not sorted"]);
            IElement messages = page.ByTestId("receipt-check-messages");
            (messages.CompareDocumentPosition(splits[0]) & DocumentPositions.Following).ShouldBe(DocumentPositions.Following);
        }

        void ItShouldSaveToTheReceiptsPayment() => form.GetAttribute("hx-post").ShouldBe($"/receipts/{shop.Year}/{id}/payment");
    }

    [Test]
    public async Task AReceiptThatCouldntBeReadOpensAnEmptyFormBesideItsPhotosMarkedCouldntRead()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, ReceiptReading.Empty, photos: 1);
        await ReceiptHosts.SetStatusAsync(fixture, id, "CouldntRead", Cancellation);

        IHtmlDocument page = await (await shop.Client.GetAsync(shop.Page(id), Cancellation)).DocumentAsync();

        ItShouldSayItCouldntBeRead();
        ItShouldShowTheEmptyFormBesideThePhotos();
        ItShouldMarkTheAmountTheDateAndTheNoteAsCouldntRead();
        ItShouldOfferToDiscardIt();

        void ItShouldSayItCouldntBeRead() =>
            page.ByTestId("receipt-check-couldnt-read").TextContent.ShouldContain("The slip couldn't be read");

        void ItShouldShowTheEmptyFormBesideThePhotos()
        {
            page.ByTestId("receipt-photos").QuerySelectorAll("a.mnl-photos__thumb").Length.ShouldBe(1);
            ((IHtmlInputElement)page.ByTestId("budget-payment-date")).Value.ShouldBeEmpty();
            ((IHtmlInputElement)page.ByTestId("budget-payment-amount")).Value.ShouldBeEmpty();
            ((IHtmlInputElement)page.ByTestId("budget-payment-note")).Value.ShouldBeEmpty();
            ((IHtmlSelectElement)page.ByTestId("budget-payment-member")).Value.ShouldBe(shop.Member.ToString());
            ((IHtmlSelectElement)page.ByTestId("budget-payment-split-target")).Value.ShouldBeEmpty();
            page.FindByTestId("receipt-check-messages").ShouldBeNull();
        }

        void ItShouldMarkTheAmountTheDateAndTheNoteAsCouldntRead() =>
            new[] { "budget-payment-amount-field", "budget-payment-date-field", "budget-payment-note-field" }
                .ShouldAllBe(field => page.ByTestId(field).TextContent.Contains("Couldn't read"));

        void ItShouldOfferToDiscardIt() =>
            page.ByTestId("receipt-check-discard").GetAttribute("hx-post").ShouldBe($"/receipts/{shop.Year}/{id}/discard");
    }

    [Test]
    public async Task OnlyTheFieldsTheAgentCouldntReadAreMarked()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)) with { Date = null, Merchant = null });

        IHtmlDocument page = await (await shop.Client.GetAsync(shop.Page(id), Cancellation)).DocumentAsync();

        page.ByTestId("budget-payment-date-field").TextContent.ShouldContain("Couldn't read");
        page.ByTestId("budget-payment-note-field").TextContent.ShouldContain("Couldn't read");
        page.ByTestId("budget-payment-amount-field").TextContent.ShouldNotContain("Couldn't read");
        page.FindByTestId("receipt-check-couldnt-read").ShouldBeNull();
    }

    [Test]
    public async Task TheMarkGoesOnceTheFieldIsFilledIn()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, ReceiptReading.Empty);
        List<KeyValuePair<string, string>> typed = Form(shop, amount: "80.00", date: $"{shop.Year}-03-14", note: "Spar", line: shop.Groceries);

        IHtmlDocument form = await (await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/refresh", [.. typed, new("changed", "note")])).DocumentAsync();

        form.ByTestId("budget-payment-amount-field").TextContent.ShouldNotContain("Couldn't read");
        form.ByTestId("budget-payment-date-field").TextContent.ShouldNotContain("Couldn't read");
        form.ByTestId("budget-payment-note-field").TextContent.ShouldNotContain("Couldn't read");
    }

    [Test]
    public async Task CloseAndCancelGoBackToTheBudgetViewTheReceiptCameFromOrElseTheYearsBudget()
    {
        await using Shop shop = await StartAsync();
        string view = $"/budgets?year={shop.Year}&panel=payments";
        Guid withView = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)), budgetView: view);
        Guid without = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)));

        IHtmlDocument fromView = await (await shop.Client.GetAsync(shop.Page(withView), Cancellation)).DocumentAsync();
        IHtmlDocument fromNowhere = await (await shop.Client.GetAsync(shop.Page(without), Cancellation)).DocumentAsync();
        IHtmlDocument refreshed = await (await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(withView)}/refresh", [.. Form(shop, line: shop.Groceries), new("changed", "kind")])).DocumentAsync();

        fromView.ByTestId("receipt-check-close").GetAttribute("href").ShouldBe(view);
        fromView.ByTestId("receipt-check-cancel").GetAttribute("href").ShouldBe(view);
        fromNowhere.ByTestId("receipt-check-close").GetAttribute("href").ShouldBe($"/budgets?year={shop.Year}");
        fromNowhere.ByTestId("receipt-check-cancel").GetAttribute("href").ShouldBe($"/budgets?year={shop.Year}");
        refreshed.ByTestId("receipt-check-cancel").GetAttribute("href").ShouldBe(view);
    }

    [Test]
    public async Task SavingGoesBackToTheReceiptsListWhileOthersWaitAndOtherwiseToTheBudget()
    {
        await using Shop shop = await StartAsync();
        string view = $"/budgets?year={shop.Year}&panel=payments";
        Guid first = await AddReceiptAsync(shop, Reading(shop, 80m, Split(shop.Groceries, 50m), Split(shop.Water, 30m)), budgetView: view);
        Guid second = await AddReceiptAsync(shop, Reading(shop, 60m, Split(shop.Water, 60m)), budgetView: view);

        HttpResponseMessage whileOthersWait = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(first)}/payment", Checked(shop));
        HttpResponseMessage last = await shop.Client.HtmxAsync(
            HttpMethod.Post, $"{shop.Page(second)}/payment", Form(shop, amount: "60.00", date: $"{shop.Year}-03-14", note: "Spar", line: shop.Water));

        ItShouldGoToTheListWhileAnotherReceiptWaits();
        ItShouldGoToTheBudgetViewWhenItWasTheLast();
        ItShouldRecordBothPaymentsAndDeleteTheReceipts();

        void ItShouldGoToTheListWhileAnotherReceiptWaits()
        {
            whileOthersWait.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            Location(whileOthersWait).ShouldBe($"/receipts?view={Uri.EscapeDataString(view)}");
        }

        void ItShouldGoToTheBudgetViewWhenItWasTheLast()
        {
            last.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            Location(last).ShouldBe(view);
        }

        void ItShouldRecordBothPaymentsAndDeleteTheReceipts()
        {
            ReceiptsStoredAsync().Result.ShouldBe(0);
            PaymentsAsync(shop, shop.Groceries).Result.Select(p => p.SplitAmount).ShouldBe([50m]);
            PaymentsAsync(shop, shop.Water).Result.Select(p => p.SplitAmount).ShouldBe([30m, 60m], ignoreOrder: true);
        }
    }

    [Test]
    public async Task SavingAReceiptSentFromNoViewGoesToTheYearsBudget()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)));

        HttpResponseMessage response = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/payment", Checked(shop));

        Location(response).ShouldBe($"/budgets?year={shop.Year}");
    }

    [Test]
    public async Task AFormThatIsntFilledInIsShownAgainWithItsErrorsAndTheReceiptStays()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 80m, Split(shop.Groceries, 50m)));
        // The shortfall's split names neither a line nor a category, and the date is missing
        List<KeyValuePair<string, string>> unplaced = Form(shop, amount: "80.00", date: string.Empty, note: "Pick n Pay", splits: [($"line:{shop.Groceries}", "50.00"), (string.Empty, "30.00")]);

        HttpResponseMessage response = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/payment", unplaced);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("error-budget-payment-date").TextContent.ShouldBe("Choose the date of the payment.");
        form.ByTestId("error-budget-payment-split-target-1").TextContent.ShouldBe("Choose a line or a category.");
        form.ByTestId("budget-payment-form").GetAttribute("hx-post").ShouldBe($"/receipts/{shop.Year}/{id}/payment");
        form.ByTestId("receipt-check-cancel").ShouldNotBeNull();
        ((IHtmlInputElement)form.ByTestId("budget-payment-note")).Value.ShouldBe("Pick n Pay");
        ReceiptsStoredAsync().Result.ShouldBe(1);
    }

    [Test]
    public async Task APaymentTheRulesRefuseIsShownAgainWithTheReasonAndTheReceiptStays()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 80m, Split(shop.Groceries, 50m)));
        // The splits add up to R60 for a payment of R80
        List<KeyValuePair<string, string>> short60 = Form(shop, amount: "80.00", date: $"{shop.Year}-03-14", note: "Pick n Pay", splits: [($"line:{shop.Groceries}", "50.00"), ($"line:{shop.Water}", "10.00")]);

        HttpResponseMessage response = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/payment", short60);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("budget-payment-form-error").TextContent.ShouldNotBeNullOrWhiteSpace();
        ((IHtmlInputElement)form.ByTestId("budget-payment-amount")).Value.ShouldBe("80.00");
        ReceiptsStoredAsync().Result.ShouldBe(1);
        PaymentsAsync(shop, shop.Groceries).Result.ShouldBeEmpty();
    }

    [Test]
    public async Task APossibleDuplicateIsWarnedOfAndSaveAnywaySavesIt()
    {
        await using Shop shop = await StartAsync();
        RecordPaymentRequest typed = new(
            PaymentKind.ExpensePayment, new DateOnly(shop.Year, 3, 14), 80m, null, "Pick n Pay", [new(shop.Groceries, null, 80m)]);
        (await shop.Client.PostAsJsonAsync($"/api/budgets/{shop.Year}/payments", typed, Cancellation)).EnsureSuccessStatusCode();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 80m, Split(shop.Groceries, 80m)));
        List<KeyValuePair<string, string>> same = Checked(shop);

        HttpResponseMessage warned = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/payment", same);
        IHtmlDocument form = await warned.DocumentAsync();
        int receiptsAfterWarning = await ReceiptsStoredAsync();
        HttpResponseMessage anyway = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/payment", [.. same, new("save-anyway", "true")]);

        warned.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("budget-payment-duplicate").TextContent.ShouldContain("already recorded");
        form.ByTestId("budget-payment-save-anyway").GetAttribute("hx-post").ShouldBe($"/receipts/{shop.Year}/{id}/payment");
        receiptsAfterWarning.ShouldBe(1);
        anyway.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        PaymentsAsync(shop, shop.Groceries).Result.Count.ShouldBe(2);
        ReceiptsStoredAsync().Result.ShouldBe(0);
    }

    [Test]
    public async Task TheFormRefreshesWithAddedSplitsAndDoesNotMatchALineFromTheNote()
    {
        await using Shop shop = await StartAsync();
        RecordPaymentRequest earlier = new(
            PaymentKind.ExpensePayment, new DateOnly(shop.Year, 2, 1), 10m, null, "Pick n Pay", [new(shop.Groceries, null, 10m)]);
        (await shop.Client.PostAsJsonAsync($"/api/budgets/{shop.Year}/payments", earlier, Cancellation)).EnsureSuccessStatusCode();
        Guid id = await AddReceiptAsync(shop, ReceiptReading.Empty);
        List<KeyValuePair<string, string>> typed = Form(shop, amount: "80.00", date: $"{shop.Year}-03-14", note: "Pick n Pay", line: null);

        IHtmlDocument noted = await (await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/refresh", [.. typed, new("changed", "note")])).DocumentAsync();
        IHtmlDocument added = await (await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/refresh", [.. typed, new("changed", "add-split")])).DocumentAsync();

        ((IHtmlSelectElement)noted.ByTestId("budget-payment-split-target")).Value.ShouldBeEmpty();
        noted.FindByTestId("receipt-check-cancel").ShouldNotBeNull();
        added.QuerySelectorAll("[data-testid='budget-payment-split']").Length.ShouldBe(2);
        added.ByTestId("budget-payment-form").GetAttribute("hx-post").ShouldBe($"/receipts/{shop.Year}/{id}/payment");
    }

    [Test]
    public async Task DiscardingFromTheCheckPageDeletesTheReceiptAndGoesWhereSavingWould()
    {
        await using Shop shop = await StartAsync();
        string view = $"/budgets?year={shop.Year}&panel=payments";
        Guid first = await AddReceiptAsync(shop, ReceiptReading.Empty, budgetView: view);
        Guid second = await AddReceiptAsync(shop, ReceiptReading.Empty, budgetView: view);

        HttpResponseMessage whileOthersWait = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(first)}/discard", []);
        HttpResponseMessage last = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(second)}/discard", []);

        Location(whileOthersWait).ShouldBe($"/receipts?view={Uri.EscapeDataString(view)}");
        Location(last).ShouldBe(view);
        ReceiptsStoredAsync().Result.ShouldBe(0);
    }

    [Test]
    [Arguments("Waiting")]
    [Arguments("Reading")]
    public async Task AReceiptNotReadYetGoesBackToTheList(string status)
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)));
        await ReceiptHosts.SetStatusAsync(fixture, id, status, Cancellation);

        HttpResponseMessage page = await shop.Client.HtmxAsync(HttpMethod.Get, shop.Page(id));
        HttpResponseMessage save = await shop.Client.HtmxAsync(HttpMethod.Post, $"{shop.Page(id)}/payment", Checked(shop));

        Location(page).ShouldBe("/receipts");
        Location(save).ShouldBe("/receipts");
        ReceiptsStoredAsync().Result.ShouldBe(1);
    }

    [Test]
    public async Task AReceiptThatIsntInTheYearGoesBackToTheList()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)));

        HttpResponseMessage unknown = await shop.Client.HtmxAsync(HttpMethod.Get, $"/receipts/{shop.Year}/{Guid.NewGuid()}");
        HttpResponseMessage otherYear = await shop.Client.HtmxAsync(HttpMethod.Get, $"/receipts/{shop.Year + 1}/{id}");

        Location(unknown).ShouldBe("/receipts");
        Location(otherYear).ShouldBe("/receipts");
    }

    [Test]
    public async Task TheReceiptsListLinksOnlyReceiptsThatCanBeChecked()
    {
        await using Shop shop = await StartAsync();
        Guid ready = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)));
        Guid couldnt = await AddReceiptAsync(shop, ReceiptReading.Empty);
        await ReceiptHosts.SetStatusAsync(fixture, couldnt, "CouldntRead", Cancellation);
        Guid reading = await AddReceiptAsync(shop, ReceiptReading.Empty);
        await ReceiptHosts.SetStatusAsync(fixture, reading, "Reading", Cancellation);

        IHtmlDocument page = await (await shop.Client.GetAsync("/receipts", Cancellation)).DocumentAsync();
        IElement[] rows = [.. page.QuerySelectorAll("[data-testid='receipt-row']")];

        rows.Single(row => row.GetAttribute("data-status") == "ready").ByTestId("receipt-check").GetAttribute("href").ShouldBe(shop.Page(ready));
        rows.Single(row => row.GetAttribute("data-status") == "unreadable").ByTestId("receipt-check").GetAttribute("href").ShouldBe(shop.Page(couldnt));
        rows.Single(row => row.GetAttribute("data-status") == "reading").FindByTestId("receipt-check").ShouldBeNull();
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, budgetEnabled: false);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string page = $"/receipts/2026/{Guid.NewGuid()}";

        HttpStatusCode[] answers =
        [
            (await client.GetAsync(page, Cancellation)).StatusCode,
            (await client.HtmxAsync(HttpMethod.Post, $"{page}/refresh", [])).StatusCode,
            (await client.HtmxAsync(HttpMethod.Post, $"{page}/payment", [])).StatusCode,
            (await client.HtmxAsync(HttpMethod.Post, $"{page}/discard", [])).StatusCode
        ];

        answers.ShouldAllBe(status => status == HttpStatusCode.NotFound);
    }

    private static string Location(HttpResponseMessage response)
    {
        response.Headers.TryGetValues("HX-Location", out IEnumerable<string>? values).ShouldBeTrue();
        using JsonDocument location = JsonDocument.Parse(values!.Single());
        return location.RootElement.GetProperty("path").GetString()!;
    }

    // The form as the check page filled it in for a receipt whose splits are on the lines, as a browser would post it
    private static List<KeyValuePair<string, string>> Checked(Shop shop) =>
        Form(shop, amount: "80.00", date: $"{shop.Year}-03-14", note: "Pick n Pay", splits: [($"line:{shop.Groceries}", "50.00"), ($"line:{shop.Water}", "30.00")]);

    private static List<KeyValuePair<string, string>> Form(
        Shop shop,
        string amount = "",
        string date = "",
        string note = "",
        Guid? line = null,
        IReadOnlyList<(string Target, string Amount)>? splits = null)
    {
        List<KeyValuePair<string, string>> form =
        [
            new("kind", "ExpensePayment"),
            new("date", date),
            new("amount", amount),
            new("member", shop.Member.ToString()),
            new("member-picked", "true"),
            new("note", note),
            new("date-year", string.Empty)
        ];
        splits ??= [(line is { } id ? $"line:{id}" : string.Empty, string.Empty)];
        foreach ((string target, string splitAmount) in splits)
        {
            form.Add(new("split-target", target));
            if (splits.Count > 1)
            {
                form.Add(new("split-amount", splitAmount));
            }
        }

        return form;
    }

    private static DateTimeOffset Taken(Shop shop) => new(shop.Year, 3, 15, 8, 0, 0, TimeSpan.Zero);

    private static ProposedSplit Split(Guid line, decimal amount) =>
        new(new LineId(line), null, Zar(amount), [new ReceiptLine("Items", Zar(amount))]);

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static ReceiptReading Reading(Shop shop, decimal total, params ProposedSplit[] splits) =>
        new ReceiptReading(
            Zar(total),
            new DateOnly(shop.Year, 3, 14),
            "Pick n Pay",
            false,
            [.. splits.SelectMany(s => s.Items)],
            null,
            false)
        {
            Splits = splits
        };

    private static async Task<List<MonthPaymentDto>> PaymentsAsync(Shop shop, Guid line) =>
        (await shop.Client.GetFromJsonAsync<List<MonthPaymentDto>>($"/api/budgets/{shop.Year}/lines/{line}/months/3/payments", Json, Cancellation))!;

    private async Task<Guid> AddReceiptAsync(Shop shop, ReceiptReading reading, int photos = 1, string? budgetView = null)
    {
        using IServiceScope scope = shop.Factory.Services.CreateScope();
        IReceiptContext context = scope.ServiceProvider.GetRequiredService<IReceiptContext>();
        Receipt receipt = Receipt.Send(
            shop.Year,
            new UserId(shop.Member),
            Taken(shop),
            [.. Enumerable.Range(1, photos).Select(n => new[] { (byte)n })],
            budgetView).Value;
        receipt.StartReading();
        receipt.Read(reading);
        context.Receipts.Add(receipt);
        await context.SaveChangesAsync(Cancellation);
        return receipt.Id.Value;
    }

    private async Task<Shop> StartAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, new DateTimeOffset(year, 3, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto home = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        CategoryDto food = await AddCategoryAsync(client, year, new AddCategoryRequest("Food", home.Id));
        CategoryDto utilities = await AddCategoryAsync(client, year, new AddCategoryRequest("Utilities", home.Id));
        User payer = await UserApiTestData.ProvisionUserAsync(
            factory.Services, $"external-{Guid.NewGuid():N}", $"member-{Guid.NewGuid():N}@menlo.app", "Receipt Test Member");
        Guid groceries = await AddLineAsync(client, year, payer, food.Id, "Groceries");
        Guid water = await AddLineAsync(client, year, payer, utilities.Id, "Water");

        HttpResponseMessage user = await client.GetAsync("/auth/user", Cancellation);
        using JsonDocument document = JsonDocument.Parse(await user.Content.ReadAsStringAsync(Cancellation));
        Guid member = Guid.Parse(document.RootElement.GetProperty("id").GetString()!);
        return new Shop(year, groceries, water, member, factory, client);
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, AddCategoryRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
    }

    private static async Task<Guid> AddLineAsync(HttpClient client, int year, User payer, Guid categoryId, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(categoryId, name, LineDirection.Expense, LineType.Variable, [new PayerDto(payer.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
    }

    private async Task<int> ReceiptsStoredAsync()
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using NpgsqlCommand count = connection.CreateCommand();
        count.CommandText = "SELECT count(*) FROM financial.receipts";
        return Convert.ToInt32(await count.ExecuteScalarAsync(Cancellation));
    }
}
