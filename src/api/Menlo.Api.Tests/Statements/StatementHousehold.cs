using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Statements;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Receipts;
using Menlo.Api.Tests.Ui;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Statements;

/// <summary>
/// A household with a budget and the statements pages open: it uploads made-up statements and works through their rows
/// the way the page does.
/// </summary>
internal sealed class StatementHousehold : IAsyncDisposable
{
    private readonly PostgresTestWebApplicationFactory _factory;

    private StatementHousehold(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        _factory = factory;
        Client = client;
        Year = year;
    }

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    public HttpClient Client { get; }

    public IServiceProvider Services => _factory.Services;

    public int Year { get; }

    public Guid Member { get; private set; }

    public Guid Food { get; private set; }

    public Guid Groceries { get; private set; }

    public Guid Transport { get; private set; }

    public Guid Salary { get; private set; }

    /// <summary>Starts a household with a budget for a year no other test uses.</summary>
    public static async Task<StatementHousehold> StartAsync(PostgresApiFixture fixture, bool withBudget = true, ScriptedModel? model = null, TimeSpan? mappingTimeout = null, bool matchItems = false, StandInEmbedder? embedder = null)
    {
        PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture, model: model, mappingTimeout: mappingTimeout, matchItems: matchItems || embedder is not null, embedder: embedder);
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        StatementHousehold household = new(factory, client, TestYears.NextWithTheYearsAround());
        household.Member = Guid.Parse((await household.PageAsync("/statements")).ByTestId("statement-member").QuerySelector("option[selected]")!.GetAttribute("value")!);
        if (withBudget)
        {
            await household.AddBudgetAsync();
        }

        return household;
    }

    public async Task AddBudgetAsync()
    {
        await PostAsync<BudgetDto>("/api/budgets", new CreateBudgetRequest(Year));
        Food = (await PostAsync<CategoryDto>($"/api/budgets/{Year}/categories", new AddCategoryRequest("Food"))).Id;
        Guid travel = (await PostAsync<CategoryDto>($"/api/budgets/{Year}/categories", new AddCategoryRequest("Travel"))).Id;
        Guid pay = (await PostAsync<CategoryDto>($"/api/budgets/{Year}/categories", new AddCategoryRequest("Pay"))).Id;
        Groceries = await AddLineAsync(Food, "Groceries", LineDirection.Expense);
        Transport = await AddLineAsync(travel, "Transport", LineDirection.Expense);
        Salary = await AddLineAsync(pay, "Salary", LineDirection.Income);
    }

    /// <summary>A cheque account statement for a month of the household's year, with balances that follow.</summary>
    public TestStatement Cheque(string month = "March", int? year = null, int firstDay = 1, int lastDay = 28) =>
        TestStatement.Cheque(Period(month, year ?? Year, firstDay, lastDay)).StartingAt(20_000m);

    /// <summary>A credit card statement for a month of the household's year.</summary>
    public TestStatement Card(string month = "March", int? year = null, int lastDay = 28) => TestStatement.Card(Period(month, year ?? Year, lastDay: lastDay));

    private static string Period(string month, int year, int firstDay = 1, int lastDay = 28) =>
        $"Statement Period : {firstDay} {month} {year} to {lastDay} {month} {year}";

    /// <summary>Uploads a statement and decides every row as not a payment, which finishes it.</summary>
    public async Task<string> UploadFinishedAsync(TestStatement statement, int rows = 1)
    {
        string url = await UploadAsync(statement);
        for (int row = 1; row <= rows; row++)
        {
            (await ChooseAsync(url, row, null, ("what", "not-a-payment"))).IsSuccessStatusCode.ShouldBeTrue();
        }

        (await ConfirmAsync(url)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return url;
    }

    /// <summary>Plans an amount for a line in one month.</summary>
    public async Task PlanAsync(Guid line, int month, decimal amount) =>
        (await Client.PutAsJsonAsync($"/api/budgets/{Year}/lines/{line}/overrides/{month}", new OverrideRequest(amount), Cancellation))
            .IsSuccessStatusCode.ShouldBeTrue();

    /// <summary>Uploads a statement and gives its page's address.</summary>
    public async Task<string> UploadAsync(TestStatement statement)
    {
        MultipartFormDataContent form = [];
        ByteArrayContent file = new(statement.ToPdf());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, StatementUpload.PdfField, "statement.pdf");
        form.Add(new StringContent(Member.ToString()), StatementUpload.MemberField);
        HttpRequestMessage request = new(HttpMethod.Post, "/statements") { Content = form };
        request.Headers.Add("HX-Request", "true");
        HttpResponseMessage response = await Client.SendAsync(request, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        return JsonDocument.Parse(response.Headers.GetValues("HX-Location").Single()).RootElement.GetProperty("path").GetString()!;
    }

    public async Task<IHtmlDocument> PageAsync(string url)
    {
        HttpResponseMessage response = await Client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    /// <summary>What each row on a page says it will be, or was decided to be. Null where nothing is known.</summary>
    public static string?[] OutcomesOf(IHtmlDocument page) =>
        [.. page.QuerySelectorAll("[data-testid='statement-row']").Select(row => row.QuerySelector("[data-testid='statement-row-outcome']")?.TextContent.Trim())];

    public async Task<string?[]> OutcomesAsync(string url) => OutcomesOf(await PageAsync(url));

    /// <summary>Sends a choice for a row with the version the page shows, unless another is given.</summary>
    public async Task<HttpResponseMessage> ChooseAsync(string url, int row, string? version = null, params (string Name, string Value)[] fields)
    {
        version ??= VersionOf(await PageAsync(url));

        return await Client.HtmxAsync(
            HttpMethod.Post,
            $"{url}/rows/{row}",
            [new("version", version), .. fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value))]);
    }

    /// <summary>Puts a row on a line, as the row's own line picker does.</summary>
    public async Task PutOnAsync(string url, int row, Guid line) =>
        (await ChooseAsync(url, row, null, ("what", "payment"), ("split-target", $"line:{line}"))).IsSuccessStatusCode.ShouldBeTrue();

    /// <summary>Confirms what the page shows.</summary>
    public async Task<HttpResponseMessage> ConfirmAsync(string url, IHtmlDocument? shown = null)
    {
        shown ??= await PageAsync(url);
        string token = shown.ByTestId("statement-confirm").Closest("form")!.QuerySelector("input[name='token']")!.GetAttribute("value")!;

        return await Client.HtmxAsync(HttpMethod.Post, $"{url}/confirm", [new("token", token)]);
    }

    public static string VersionOf(IHtmlDocument page) => page.QuerySelector("#statement-version")!.GetAttribute("value")!;

    /// <summary>Types in a payment on a line.</summary>
    public async Task<PaymentDto> TypeInAsync(Guid line, DateOnly date, decimal amount, string? note = null, PaymentKind kind = PaymentKind.ExpensePayment) =>
        await PostAsync<PaymentDto>(
            $"/api/budgets/{date.Year}/payments",
            new RecordPaymentRequest(kind, date, amount, Member, note, [new PaymentSplitRequest(line, null, amount)], SaveAnyway: true));

    /// <summary>The payments on a line in a month.</summary>
    public async Task<IReadOnlyList<MonthPaymentDto>> PaymentsAsync(Guid line, int month = 3, int? year = null) =>
        (await Client.GetFromJsonAsync<List<MonthPaymentDto>>($"/api/budgets/{year ?? Year}/lines/{line}/months/{month}/payments", Cancellation))!;

    public async Task<PlanDto> PlanAsync(int? year = null) =>
        (await Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year ?? Year}/plan", Cancellation))!;

    public async Task<T> PostAsync<T>(string url, object body)
    {
        HttpResponseMessage response = await Client.PostAsJsonAsync(url, body, Cancellation);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Cancellation));
        return (await response.Content.ReadFromJsonAsync<T>(Cancellation))!;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
    }

    public async Task<Guid> AddLineAsync(Guid category, string name, LineDirection direction) => (await PostAsync<LineDto>(
        $"/api/budgets/{Year}/lines",
        new AddLineRequest(category, name, direction, LineType.Variable, [new PayerDto(Member, 100)], new BeneficiaryDto(Household: true)))).Id;
}
