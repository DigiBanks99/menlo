using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Ui.Receipts;

/// <summary>
/// The Payments section of the budget's side rail, the receipts page and the count on the navigation, against a real
/// PostgreSQL database with the reading worker off, so a sent receipt stays Waiting.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Receipts")]
public sealed class ReceiptsPageTests(PostgresApiFixture fixture) : TestFixture
{
    // The database holds one budget per year for the whole test session, so these tests take years no other test uses
    private static int _lastYear = Random.Shared.Next(3000, 5000);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static int UnusedYear() => Interlocked.Increment(ref _lastYear);

    private static DateTimeOffset MidJuly(int year) => new(year, 7, 15, 10, 0, 0, TimeSpan.Zero);

    private sealed class Host(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public int Year { get; } = year;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
        }
    }

    private async Task<Host> StartAsync()
    {
        int year = UnusedYear();
        PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, MidJuly(year));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        return new Host(factory, client, year);
    }

    private static MultipartFormDataContent Photos(string? budgetView = null, params byte[][] photos)
    {
        MultipartFormDataContent form = [];
        form.Add(new StringContent(budgetView ?? "/budgets"), "budgetView");

        for (int index = 0; index < photos.Length; index++)
        {
            ByteArrayContent photo = new(photos[index]);
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(photo, "photos", $"photo-{index + 1}.jpg");
        }

        return form;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, int year, string? budgetView, params byte[][] photos)
    {
        HttpRequestMessage request = new(HttpMethod.Post, $"/receipts/{year}") { Content = Photos(budgetView, photos) };
        request.Headers.Add("HX-Request", "true");
        return await client.SendAsync(request, Cancellation);
    }

    private static async Task<Guid> SendThroughTheApiAsync(HttpClient client, int year)
    {
        HttpResponseMessage response = await client.PostAsync($"/api/budgets/{year}/receipts", Photos(null, TestPhotos.Jpeg()), Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<ReceiptDto>(Cancellation))!.Id;
    }

    [Test]
    public async Task ThePaymentsSectionIsFirstInTheRailAndOffersAPhoto()
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;
        int year = host.Year;

        IHtmlDocument closed = await (await client.GetAsync($"/budgets?year={year}", Cancellation)).DocumentAsync();
        IHtmlDocument open = await (await client.GetAsync($"/budgets?year={year}&panel=payments", Cancellation)).DocumentAsync();
        IElement input = open.ByTestId("receipt-photos");
        IElement form = open.ByTestId("receipt-upload-form");

        ItShouldPutPaymentsFirstInTheRail();
        ItShouldOfferAnImageInputForUpToThreePhotos();
        ItShouldNotForceTheCamera();
        ItShouldPostTheFormAsMultipartAndSwapItself();
        ItShouldRememberTheBudgetViewItWasSentFrom();
        ItShouldLinkToAllReceiptsAndBackToThisView();

        void ItShouldPutPaymentsFirstInTheRail() =>
            closed.ByTestId("budget-rail").QuerySelectorAll("a").First().GetAttribute("title").ShouldBe("Payments");

        void ItShouldOfferAnImageInputForUpToThreePhotos() => input.ShouldSatisfyAllConditions(
            i => i.GetAttribute("type").ShouldBe("file"),
            i => i.GetAttribute("accept").ShouldBe("image/*"),
            i => i.HasAttribute("multiple").ShouldBeTrue(),
            i => open.ByTestId("receipt-upload-form").TextContent.ShouldContain("Up to 3 photos"));

        // With no capture attribute an Android phone offers the camera or the photos already on it
        void ItShouldNotForceTheCamera() => input.HasAttribute("capture").ShouldBeFalse();

        void ItShouldPostTheFormAsMultipartAndSwapItself() => form.ShouldSatisfyAllConditions(
            f => f.GetAttribute("hx-post").ShouldBe($"/receipts/{year}"),
            f => f.GetAttribute("enctype").ShouldBe("multipart/form-data"),
            f => f.GetAttribute("hx-encoding").ShouldBe("multipart/form-data"),
            f => f.GetAttribute("hx-target").ShouldBe("this"),
            f => f.GetAttribute("hx-swap").ShouldBe("outerHTML"));

        void ItShouldRememberTheBudgetViewItWasSentFrom() =>
            form.QuerySelector("input[name='budgetView']")!.GetAttribute("value").ShouldBe($"/budgets?year={year}&panel=payments");

        void ItShouldLinkToAllReceiptsAndBackToThisView() =>
            open.ByTestId("all-receipts").GetAttribute("href")
                .ShouldBe($"/receipts?view={Uri.EscapeDataString($"/budgets?year={year}&panel=payments")}");
    }

    [Test]
    public async Task AMemberSendsTwoPhotosOfASlip()
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;
        int year = host.Year;
        string view = $"/budgets?year={year}&panel=payments";

        HttpResponseMessage response = await SendAsync(client, year, view, TestPhotos.Jpeg(), TestPhotos.Png());
        IHtmlDocument form = await response.DocumentAsync();
        ReceiptSummaryDto[] receipts = (await client.GetFromJsonAsync<ReceiptSummaryDto[]>($"/api/budgets/{year}/receipts", Cancellation))!;
        IHtmlDocument page = await (await client.GetAsync(view, Cancellation)).DocumentAsync();

        ItShouldSaySheIsBeingRead();
        ItShouldStoreAWaitingReceiptWithBothPhotos();
        ItShouldKeepTheViewItCameFrom();
        ItShouldListItInTheRail();

        void ItShouldSaySheIsBeingRead() => form.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.OK),
            () => form.ByTestId("receipt-upload-sent").TextContent.Trim().ShouldBe("Reading the slip… You can close this."),
            () => form.FindByTestId("receipt-upload-form").ShouldNotBeNull());

        void ItShouldStoreAWaitingReceiptWithBothPhotos() => receipts.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            r => r.Status.ShouldBe("Waiting"),
            r => r.Photos.ShouldBe(2));

        void ItShouldKeepTheViewItCameFrom() => receipts.Single().BudgetView.ShouldBe(view);

        void ItShouldListItInTheRail() => page.ByTestId("budget-rail-panel").ShouldSatisfyAllConditions(
            p => p.QuerySelectorAll("[data-testid='receipt-row']").ShouldHaveSingleItem(),
            p => p.ByTestId("receipt-status").TextContent.Trim().ShouldBe("Waiting"));
    }

    [Test]
    public async Task AMemberSendsAFourthPhoto()
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;
        int year = host.Year;

        HttpResponseMessage response = await SendAsync(client, year, null, TestPhotos.Jpeg(), TestPhotos.Jpeg(), TestPhotos.Jpeg(), TestPhotos.Jpeg());
        IHtmlDocument form = await response.DocumentAsync();
        ReceiptSummaryDto[] receipts = (await client.GetFromJsonAsync<ReceiptSummaryDto[]>($"/api/budgets/{year}/receipts", Cancellation))!;

        ItShouldRefuseItWithAMessage();
        ItShouldKeepNothing();

        void ItShouldRefuseItWithAMessage() => form.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity),
            () => form.ByTestId("error-receipt-photos").TextContent.ShouldBe("A receipt holds at most 3 photos, but 4 were sent."));

        void ItShouldKeepNothing() => receipts.ShouldBeEmpty();
    }

    [Test]
    public async Task AMemberSendsNothingOrAFileThatIsNotAPhoto()
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;
        int year = host.Year;

        HttpResponseMessage none = await SendAsync(client, year, null);
        HttpResponseMessage notAPhoto = await SendAsync(client, year, null, "not a photo"u8.ToArray());

        none.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await none.DocumentAsync()).ByTestId("error-receipt-photos").TextContent.ShouldBe("Send at least one photo of the slip.");
        notAPhoto.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await notAPhoto.DocumentAsync()).ByTestId("error-receipt-photos").TextContent.ShouldContain("isn't a photo");
    }

    [Test]
    public async Task AllReceiptsShowsEveryStatusWithDiscardAndTheCount()
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;
        int year = host.Year;
        string[] statuses = ["Waiting", "Reading", "ReadyToCheck", "CouldntRead"];
        foreach (string status in statuses)
        {
            await ReceiptHosts.SetStatusAsync(fixture, await SendThroughTheApiAsync(client, year), status, Cancellation);
        }

        HttpResponseMessage response = await client.GetAsync($"/receipts?view={Uri.EscapeDataString($"/budgets?year={year}")}", Cancellation);
        IHtmlDocument document = await response.DocumentAsync();
        IElement[] rows = [.. document.QuerySelectorAll("[data-testid='receipt-row']")];

        ItShouldListEveryReceiptWithItsStatus();
        ItShouldOfferDiscardWithAConfirm();
        ItShouldShowTheCountOfAllOfThem();
        ItShouldCloseBackToTheView();
        ItShouldListenForStatusChangesAndTheCount();

        void ItShouldListEveryReceiptWithItsStatus()
        {
            document.Title.ShouldBe("All receipts · Menlo");
            rows.Select(r => r.GetAttribute("data-status")).Order().ShouldBe(["reading", "ready", "unreadable", "waiting"]);
            rows.Select(r => r.ByTestId("receipt-status").TextContent.Trim()).Order()
                .ShouldBe(["Couldn't read", "Reading", "Ready to check", "Waiting"]);
        }

        void ItShouldOfferDiscardWithAConfirm() => rows.ShouldAllBe(r =>
            r.ByTestId("receipt-discard").GetAttribute("hx-delete")!.StartsWith($"/receipts/{year}/")
            && r.ByTestId("receipt-discard").GetAttribute("hx-confirm")!.Contains("Discard this receipt?")
            && r.ByTestId("receipt-discard").GetAttribute("hx-target") == "closest [data-receipt-list]");

        void ItShouldShowTheCountOfAllOfThem() =>
            document.ByTestId("receipts-page-count").TextContent.Trim().ShouldBe("4 receipts waiting to be checked");

        void ItShouldCloseBackToTheView() => document.ByTestId("receipts-close").GetAttribute("href").ShouldBe($"/budgets?year={year}");

        void ItShouldListenForStatusChangesAndTheCount()
        {
            document.ByTestId("receipt-list-region").GetAttribute("sse-swap").ShouldBe("receipts");
            document.ByTestId("receipts-page-count").GetAttribute("sse-swap").ShouldBe("count");
        }
    }

    [Test]
    [Arguments(null, "/budgets")]
    [Arguments("/budgets?year=2031&panel=payments", "/budgets?year=2031&panel=payments")]
    [Arguments("https://evil.example/", "/budgets")]
    [Arguments("//evil.example/", "/budgets")]
    public async Task CloseGoesBackToAViewInMenloAndNowhereElse(string? view, string expected)
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;

        IHtmlDocument document = await (await client.GetAsync(
            view is null ? "/receipts" : $"/receipts?view={Uri.EscapeDataString(view)}", Cancellation)).DocumentAsync();

        document.ByTestId("receipts-close").GetAttribute("href").ShouldBe(expected);
        document.ByTestId("receipts-empty").TextContent.ShouldBe("No receipts waiting.");
    }

    [Test]
    public async Task AMemberDiscardsAReceipt()
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;
        int year = host.Year;
        Guid keep = await SendThroughTheApiAsync(client, year);
        Guid discard = await SendThroughTheApiAsync(client, year);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Delete, $"/receipts/{year}/{discard}");
        IHtmlDocument list = await response.DocumentAsync();
        HttpResponseMessage again = await client.HtmxAsync(HttpMethod.Delete, $"/receipts/{year}/{discard}");
        HttpResponseMessage gone = await client.GetAsync($"/api/budgets/{year}/receipts/{discard}", Cancellation);
        HttpResponseMessage kept = await client.GetAsync($"/api/budgets/{year}/receipts/{keep}", Cancellation);

        ItShouldAnswerWithTheListWithoutIt();
        ItShouldSayItWasDiscarded();
        ItShouldDeleteIt();
        ItShouldTakeASecondDiscardInStride();

        void ItShouldAnswerWithTheListWithoutIt() => list.ShouldSatisfyAllConditions(
            () => response.StatusCode.ShouldBe(HttpStatusCode.OK),
            () => list.QuerySelectorAll("[data-testid='receipt-row']").ShouldHaveSingleItem(),
            () => list.ByTestId("receipt-discard").GetAttribute("hx-delete").ShouldBe($"/receipts/{year}/{keep}"));

        void ItShouldSayItWasDiscarded() => response.Triggers().ShouldContain("Receipt discarded.");

        void ItShouldDeleteIt()
        {
            gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            kept.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        void ItShouldTakeASecondDiscardInStride()
        {
            again.StatusCode.ShouldBe(HttpStatusCode.OK);
            again.Triggers().ShouldContain("already gone");
        }
    }

    [Test]
    public async Task EveryPageWithTheNavigationShowsTheCount()
    {
        await using Host host = await StartAsync();
        HttpClient client = host.Client;
        int year = host.Year;
        IHtmlDocument none = await (await client.GetAsync("/", Cancellation)).DocumentAsync();
        await SendThroughTheApiAsync(client, year);
        await SendThroughTheApiAsync(client, year);

        IHtmlDocument home = await (await client.GetAsync("/", Cancellation)).DocumentAsync();
        IHtmlDocument budget = await (await client.GetAsync($"/budgets?year={year}", Cancellation)).DocumentAsync();

        ItShouldShowNothingWhileNoneAreWaiting();
        ItShouldShowTheCountOnTheNavigation();
        ItShouldShowTheCountOnTheRailsIcon();
        ItShouldLetTheBadgeBeUpdatedOverServerSentEvents();

        void ItShouldShowNothingWhileNoneAreWaiting() =>
            none.ByTestId("mnl-nav-badge-/budgets").QuerySelector("*").ShouldBeNull();

        void ItShouldShowTheCountOnTheNavigation() =>
            home.ByTestId("mnl-nav-badge-/budgets").TextContent.Trim().ShouldBe("2 receipts waiting to be checked");

        void ItShouldShowTheCountOnTheRailsIcon() =>
            budget.ByTestId("budget-rail-count").TextContent.Trim().ShouldBe("2 receipts waiting to be checked");

        void ItShouldLetTheBadgeBeUpdatedOverServerSentEvents()
        {
            home.ByTestId("mnl-nav-badge-/budgets").GetAttribute("sse-swap").ShouldBe("count");
            IElement live = home.ByTestId("app-page-live");
            live.GetAttribute("hx-ext").ShouldBe("sse");
            live.GetAttribute("sse-connect").ShouldBe("/api/receipts/events");
            home.QuerySelector("script[src*='htmx-ext-sse']").ShouldNotBeNull();
        }
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, budgetEnabled: false);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage page = await client.GetAsync("/receipts", Cancellation);
        HttpResponseMessage send = await SendAsync(client, 2026, null, TestPhotos.Jpeg());
        HttpResponseMessage discard = await client.HtmxAsync(HttpMethod.Delete, $"/receipts/2026/{Guid.NewGuid()}");
        HttpResponseMessage home = await client.GetAsync("/", Cancellation);
        IHtmlDocument document = await home.DocumentAsync();

        page.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        send.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        discard.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        document.QuerySelector("[hx-ext='sse']").ShouldBeNull();
        document.QuerySelector("script[src*='htmx-ext-sse']").ShouldBeNull();
    }
}
