using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Statements;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Statements;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Statements;

/// <summary>
/// The statements pages against a real PostgreSQL database, with made-up statements.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class StatementsPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[]? pdf, string? memberId = null)
    {
        memberId ??= (await PageAsync(client, "/statements")).ByTestId("statement-member").QuerySelector("option[selected]")!.GetAttribute("value");
        MultipartFormDataContent form = [];
        ByteArrayContent file = new(pdf ?? []);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");

        // A browser sends a file field left blank as a part with an empty file name
        file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = StatementUpload.PdfField,
            FileName = pdf is null ? "\"\"" : "statement.pdf"
        };
        form.Add(file);
        form.Add(new StringContent(memberId!), StatementUpload.MemberField);

        HttpRequestMessage request = new(HttpMethod.Post, "/statements") { Content = form };
        request.Headers.Add("HX-Request", "true");
        return await client.SendAsync(request, Cancellation);
    }

    private static async Task<IHtmlDocument> PageAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    // Where htmx is told to go next
    private static string LocationOf(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return JsonDocument.Parse(response.Headers.GetValues("HX-Location").Single()).RootElement.GetProperty("path").GetString()!;
    }

    // Each row's date, description, amount and badges
    private static string[][] CellsOf(IHtmlDocument page) =>
    [
        .. page.QuerySelectorAll("[data-testid='statement-row']").Select(row => (string[])
        [
            row.QuerySelector(".statement-row__date")!.TextContent,
            row.QuerySelector(".statement-row__description")!.TextContent.Trim(),
            row.QuerySelector(".statement-row__amount")!.TextContent.Replace('\u00a0', ' '),
            string.Join(", ", row.QuerySelectorAll(".statement-row__what .mnl-badge").Select(badge => badge.TextContent.Trim()))
        ])
    ];

    [Test]
    public async Task AMemberUploadsAStatementAndSeesItsRows()
    {
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        string url = LocationOf(await UploadAsync(client, TestStatement.ChequeSample().ToPdf()));
        IHtmlDocument page = await PageAsync(client, url);
        IHtmlDocument list = await PageAsync(client, "/statements");

        ItShouldSayWhatTheStatementIs();
        ItShouldShowEveryRowInOrder();
        ItShouldCountTheUnreadRowAndMarkTheGap();
        ItShouldNotAskForTheDays();
        ItShouldListTheStatement();

        void ItShouldSayWhatTheStatementIs()
        {
            page.ByTestId("statement-page").TextContent.ShouldContain("Cheque account");
            page.ByTestId("statement-period").TextContent.ShouldBe("16 Nov 2026 to 15 Dec 2026");
        }

        void ItShouldShowEveryRowInOrder() => CellsOf(page).ShouldBe(
        [
            ["18 Nov 2026", "Corner Shop", "R 250.00", ""],
            ["25 Nov 2026", "Pay From Acme Widgets", "R 12 500.00", "Money in"],
            ["", "28 Nov Smudged ####", "", "Couldn't read"],
            ["1 Dec 2026", "Monthly Fee", "R 99.00", "Balance doesn't follow"]
        ]);

        void ItShouldCountTheUnreadRowAndMarkTheGap()
        {
            page.ByTestId("statement-unread").TextContent.ShouldContain("couldn't read 1 row");
            page.FindByTestId("statement-gaps").ShouldNotBeNull();
        }

        void ItShouldNotAskForTheDays() => page.FindByTestId("statement-period-form").ShouldBeNull();

        void ItShouldListTheStatement()
        {
            IElement item = list.ByTestId("statement-item");
            item.GetAttribute("href").ShouldBe(url);
            item.TextContent.ShouldContain("Cheque account");
            item.TextContent.ShouldContain("16 Nov 2026 to 15 Dec 2026 · 4 rows");
        }
    }

    public static IEnumerable<Func<(string Name, byte[]? Pdf, string[] Passwords, string Message)>> Refusals()
    {
        yield return () => ("wrong password", TestStatement.ChequeSample().ToPdf(), ["wrong", "also wrong"], "None of the statement passwords");
        yield return () => ("no password", TestStatement.ChequeSample().ToPdf(), [], "no statement password is set up");
        yield return () => ("blank password", TestStatement.ChequeSample().ToPdf(), ["", ""], "no statement password is set up");
        yield return () => ("not a PDF", "a text file"u8.ToArray(), StatementHosts.Passwords, "isn't a PDF");
        yield return () => ("unknown layout", LetterPdf(), StatementHosts.Passwords, "doesn't look like an FNB");
        yield return () => ("no rows", TestStatement.Card().ToPdf(), StatementHosts.Passwords, "found no rows");
        yield return () => ("too large", new byte[StatementUpload.MaxPdfBytes + 1], StatementHosts.Passwords, "larger than 10 MB");
        yield return () => ("no file", null, StatementHosts.Passwords, "Choose the statement's PDF");
    }

    private static byte[] LetterPdf()
    {
        TestPdf letter = new();
        letter.WriteAt(40, 800, "Dear reader");
        return letter.ToArray(TestStatement.Password);
    }

    [Test]
    [MethodDataSource(nameof(Refusals))]
    public async Task ARefusedFileLeavesNothingBehind(string name, byte[]? pdf, string[] passwords, string message)
    {
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture, passwords: passwords);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await UploadAsync(client, pdf);
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, name);
        form.ByTestId("error-statement").TextContent.ShouldContain(message);
        form.ByTestId("statement-member").QuerySelector("option[selected]")!.GetAttribute("value").ShouldNotBeNullOrEmpty();
        (await StatementHosts.CountAsync(fixture, Cancellation)).ShouldBe(0);
    }

    [Test]
    [Arguments("")]
    [Arguments("not-an-id")]
    [Arguments("11111111-2222-3333-4444-555555555555")]
    public async Task AnUploadNeedsAMember(string memberId)
    {
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await UploadAsync(client, TestStatement.ChequeSample().ToPdf(), memberId);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await response.DocumentAsync()).ByTestId("error-memberId").TextContent.ShouldBe("Choose whose statement it is.");
        (await StatementHosts.CountAsync(fixture, Cancellation)).ShouldBe(0);
    }

    [Test]
    public async Task AFormThatIsNotMultipartIsRefused()
    {
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, "/statements", [new("memberId", "x")]);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async Task ThePageAsksForTheDaysWhenTheyCouldNotBeRead()
    {
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string url = LocationOf(await UploadAsync(client, TestStatement.Card(period: null)
            .Row("31 Dec", "Corner Shop", "10.00")
            .Row("02 Jan", "Bakery", "20.00")
            .ToPdf()));

        IHtmlDocument asking = await PageAsync(client, url);
        HttpResponseMessage blank = await SetPeriodAsync("", "");
        HttpResponseMessage backwards = await SetPeriodAsync("2027-01-15", "2026-12-16");
        HttpResponseMessage saved = await SetPeriodAsync("2026-12-16", "2027-01-15");
        IHtmlDocument page = await PageAsync(client, url);
        HttpResponseMessage again = await SetPeriodAsync("2025-12-16", "2026-01-15");
        HttpResponseMessage unknown = await client.HtmxAsync(
            HttpMethod.Post, $"/statements/{Guid.NewGuid()}/period", [new("firstDay", "2026-12-16"), new("lastDay", "2027-01-15")]);

        ItShouldAskAndShowTheDatesAsPrinted();
        await ItShouldRefuseDaysThatMakeNoSense();
        ItShouldDateTheRows();
        ItShouldKeepTheDaysFirstSaved();

        Task<HttpResponseMessage> SetPeriodAsync(string first, string last) =>
            client.HtmxAsync(HttpMethod.Post, $"{url}/period", [new("firstDay", first), new("lastDay", last)]);

        void ItShouldAskAndShowTheDatesAsPrinted()
        {
            asking.FindByTestId("statement-period-form").ShouldNotBeNull();
            CellsOf(asking).Select(cells => cells[0]).ShouldBe(["31 Dec", "2 Jan"]);
        }

        async Task ItShouldRefuseDaysThatMakeNoSense()
        {
            blank.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            IHtmlDocument blankForm = await blank.DocumentAsync();
            blankForm.FindByTestId("error-firstDay").ShouldNotBeNull();
            blankForm.FindByTestId("error-lastDay").ShouldNotBeNull();
            backwards.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await backwards.DocumentAsync()).ByTestId("error-lastDay").TextContent.ShouldContain("before the first day");
        }

        void ItShouldDateTheRows()
        {
            LocationOf(saved).ShouldBe(url);
            page.FindByTestId("statement-period-form").ShouldBeNull();
            page.ByTestId("statement-period").TextContent.ShouldBe("16 Dec 2026 to 15 Jan 2027");
            CellsOf(page).Select(cells => cells[0]).ShouldBe(["31 Dec 2026", "2 Jan 2027"]);
        }

        void ItShouldKeepTheDaysFirstSaved()
        {
            LocationOf(again).ShouldBe(url);
            LocationOf(unknown).ShouldBe("/statements");
        }
    }

    [Test]
    public async Task ADiscardedStatementIsGone()
    {
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string url = LocationOf(await UploadAsync(client, TestStatement.ChequeSample().ToPdf()));

        string? question = (await PageAsync(client, url)).ByTestId("statement-discard").GetAttribute("hx-confirm");
        HttpResponseMessage discarded = await client.HtmxAsync(HttpMethod.Post, $"{url}/discard");
        IHtmlDocument list = await PageAsync(client, "/statements");
        HttpResponseMessage again = await client.HtmxAsync(HttpMethod.Post, $"{url}/discard");
        HttpResponseMessage opened = await client.HtmxAsync(HttpMethod.Get, url);
        IHtmlDocument told = await PageAsync(client, "/statements");

        question.ShouldBe("Discard this statement? Its rows are deleted for good.");
        LocationOf(discarded).ShouldBe("/statements");
        (await StatementHosts.CountAsync(fixture, Cancellation)).ShouldBe(0);
        list.FindByTestId("statements-empty").ShouldNotBeNull();
        list.Body!.TextContent.ShouldContain("Statement discarded.");
        LocationOf(again).ShouldBe("/statements");
        LocationOf(opened).ShouldBe("/statements");
        told.Body!.TextContent.ShouldContain("That statement is already gone.");
    }

    [Test]
    public async Task AnUploadChangesNothingInTheBudget()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage added = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        CategoryDto home = (await added.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
        string member = (await PageAsync(client, "/statements")).ByTestId("statement-member").QuerySelector("option[selected]")!.GetAttribute("value")!;
        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payments",
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(year, 1, 5), 75m, Guid.Parse(member), null, [new PaymentSplitRequest(null, home.Id, 75m)]),
            Cancellation)).EnsureSuccessStatusCode();

        string before = await client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);
        LocationOf(await UploadAsync(client, TestStatement.Cheque($"Statement Period : 1 January {year} to 31 January {year}")
            .Row("05 Jan", "Corner Shop", "250.00", "1,750.00Cr")
            .ToPdf()));
        string after = await client.GetStringAsync($"/api/budgets/{year}/plan", Cancellation);

        before.ShouldContain("75");
        after.ShouldBe(before);
    }

    [Test]
    public async Task ThePagesAnswer404WhileTheBudgetIsOff()
    {
        await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture, budgetEnabled: false);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string statement = $"/statements/{Guid.NewGuid()}";

        (await client.GetAsync("/statements", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync("/statements/not-found", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync(statement, Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await UploadAsync(client, TestStatement.ChequeSample().ToPdf(), "any")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.HtmxAsync(HttpMethod.Post, $"{statement}/period")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.HtmxAsync(HttpMethod.Post, $"{statement}/discard")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
