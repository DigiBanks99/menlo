using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// A payslip's hourly rate and hours on its page, against a real PostgreSQL database. It is March of the budget's year. The
/// payslip earns R10 000 in wages, and its tax is 25% of the gross.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetHourlyPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task SettingUpPlansThePayTheTaxAndTheNetPayAndKeepsTheLines()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument before = await setup.PageAsync("?pay=hourly");
        IHtmlDocument form = await setup.GetAsync("/hourly/edit");
        HttpResponseMessage saved = await setup.SetUpAsync();
        IHtmlDocument page = await setup.PageAsync();
        IHtmlDocument grid = await setup.GridAsync($"&edit={setup.Payslip.NetPay.CategoryId}");
        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Wages}/adjust")).DocumentAsync();

        before.ByTestId("hourly-set-up").GetAttribute("hx-get").ShouldBe($"{setup.PayslipUrl}/hourly/edit");
        ((IHtmlSelectElement)form.ByTestId("hourly-input-month")).Value.ShouldBe("3");
        ((IHtmlSelectElement)form.ByTestId("hourly-input-line")).Value.ShouldBe($"{setup.Wages}");
        form.Body!.TextContent.ShouldContain("not the month they are worked in");
        saved.Triggers().ShouldContain("budget-changed");
        Toast(saved).ShouldBe(
            $"Set up the hourly rate. Net pay becomes {MoneyFormat.Rand(24_000m)} from March {setup.Year}, {MoneyFormat.Rand(16_500m)} more than before.");
        page.ByTestId("hourly-typed-amount").TextContent.Trim().ShouldBe($"{MoneyFormat.Rand(400m)} an hour");
        page.ByTestId("hourly-typed-from").TextContent.Trim().ShouldBe($"from December {setup.Year - 1}");
        page.ByTestId("hourly-line-name").TextContent.Trim().ShouldBe("Wages");
        page.ByTestId("budget-pay-follows").TextContent.ShouldContain("25%");
        page.QuerySelectorAll("[data-testid='hours-over']").Length.ShouldBe(2);
        page.ByTestId("hours-3").GetAttribute("value").ShouldBe("80");
        NetPay(page).ShouldBe([0m, 0m, .. Enumerable.Repeat(24_000m, 10)]);
        grid.ByTestId("budget-plan-form").TextContent.ShouldContain("Worked out from the payslip's hourly rate");
        panel.Body!.TextContent.ShouldContain("worked out from the hourly rate and the hours");
    }

    [Test]
    public async Task FillingInPutsTheNumberInEveryOpenMonthAndSavesNothing()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Get, $"{setup.PayslipUrl}/hourly/hours/fill?every=64,5&hours-4=10");
        IHtmlDocument filled = await response.DocumentAsync();
        HttpResponseMessage wrong = await setup.Client.HtmxAsync(HttpMethod.Get, $"{setup.PayslipUrl}/hourly/hours/fill?every=745&hours-4=10");
        IHtmlDocument refused = await wrong.DocumentAsync();

        Toast(response).ShouldContain("64.5 hours");
        Hours(filled).ShouldBe(["80", "80", .. Enumerable.Repeat("64.5", 10)]);
        wrong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.ByTestId("error-hours-every").TextContent.ShouldContain("0 to 744");
        refused.ByTestId("hours-4").GetAttribute("value").ShouldBe("10");
        Hours(await setup.PageAsync()).ShouldAllBe(hours => hours == "80");
    }

    [Test]
    public async Task SavingHoursSaysWhatTheYearBecomesAndFrozenMonthsKeepTheirs()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        HttpResponseMessage saved = await setup.SaveHoursAsync((1, "10"), (2, "nothing"), (4, "64"));
        IHtmlDocument page = await setup.PageAsync();
        HttpResponseMessage moved = await setup.SaveHoursAsync((5, "64"));
        HttpResponseMessage same = await setup.SaveHoursAsync((5, "64"));
        HttpResponseMessage wrong = await setup.SaveHoursAsync((6, "80.125"), (7, ""));
        IHtmlDocument refused = await wrong.DocumentAsync();

        Toast(saved).ShouldBe(
            $"Saved the hours. Net pay for {setup.Year} becomes {MoneyFormat.Rand(235_200m)}, {MoneyFormat.Rand(4_800m)} less than before.");
        Hours(page).ShouldBe(["80", "80", "80", "64", .. Enumerable.Repeat("80", 8)]);
        NetPay(page).ShouldBe([0m, 0m, 24_000m, 19_200m, .. Enumerable.Repeat(24_000m, 8)]);
        Toast(moved).ShouldBe($"Saved the hours. Net pay for {setup.Year} stays {MoneyFormat.Rand(235_200m)}.");
        Toast(same).ShouldBe("Saved the hours. The net pay stays the same.");
        wrong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.ByTestId("error-hours-6").TextContent.ShouldContain("two decimals");
        refused.ByTestId("error-hours-7").ShouldNotBeNull();
        refused.ByTestId("hours-6").GetAttribute("value").ShouldBe("80.125");
    }

    [Test]
    public async Task ARealRateCountsFromItsMonthShowsTheDifferenceFirstAndCanBeRemoved()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        IHtmlDocument compared = await setup.GetAsync("/hourly/rates/new?month=5&rate=420");
        HttpResponseMessage typed = await setup.TypeRateAsync("5", "420");
        IHtmlDocument page = await setup.PageAsync();
        HttpResponseMessage wrong = await setup.TypeRateAsync("", "0");
        IHtmlDocument refused = await wrong.DocumentAsync();
        HttpResponseMessage tooHigh = await setup.TypeRateAsync("5", "9999999999999999");
        HttpResponseMessage removed = await setup.PostFormAsync("/hourly/rates/5/remove");

        compared.ByTestId("type-rate-panel").TextContent.ShouldContain("Type a real rate");
        compared.ByTestId("type-rate-compare").TextContent.Trim()
            .ShouldBe($"Menlo has {MoneyFormat.Rand(400m)} for May {setup.Year}. Yours is {MoneyFormat.Rand(20m)} more.");
        Toast(typed).ShouldBe(
            $"Saved the rate of May {setup.Year}. Net pay becomes {MoneyFormat.Rand(25_200m)} from May {setup.Year}, {MoneyFormat.Rand(1_200m)} more than before.");
        NetPay(page).ShouldBe([0m, 0m, 24_000m, 24_000m, .. Enumerable.Repeat(25_200m, 8)]);
        page.QuerySelectorAll("[data-testid='hourly-typed-remove']").ShouldHaveSingleItem()
            .GetAttribute("hx-post").ShouldBe($"{setup.PayslipUrl}/hourly/rates/5/remove");
        refused.ByTestId("error-type-rate-month").ShouldNotBeNull();
        refused.ByTestId("error-type-rate-amount").TextContent.ShouldContain("above R0");
        (await tooHigh.DocumentAsync()).ByTestId("error-type-rate-amount").TextContent.ShouldContain("too high");
        Toast(removed).ShouldStartWith($"Removed the rate of May {setup.Year}. Net pay becomes {MoneyFormat.Rand(24_000m)}");
        Toast(await setup.PostFormAsync("/hourly/rates/0/remove")).ShouldContain("first rate can't be removed");
    }

    [Test]
    public async Task WhatIsWrongIsSaidAtItsField()
    {
        await using Setup setup = await SetupAsync();

        await ItShouldRefuseAsync("error-hourly-month", Form("13", "400", "80", $"{setup.Wages}"));
        await ItShouldRefuseAsync("error-hourly-rate", Form("0", "0", "80", $"{setup.Wages}"));
        await ItShouldRefuseAsync("error-hourly-every", Form("0", "400", "745", $"{setup.Wages}"));
        await ItShouldRefuseAsync("error-hourly-line", Form("0", "400", "80", ""));
        await ItShouldRefuseAsync("error-hourly-line", Form("0", "400", "80", "new"));
        await ItShouldRefuseAsync("error-hourly-line", Form("0", "400", "80", $"{Guid.NewGuid()}"));

        (await setup.PageAsync("?pay=hourly")).FindByTestId("hourly-empty").ShouldNotBeNull();

        async Task ItShouldRefuseAsync(string field, KeyValuePair<string, string>[] form)
        {
            HttpResponseMessage refused = await setup.PostFormAsync("/hourly", form);
            refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await refused.DocumentAsync()).FindByTestId(field).ShouldNotBeNull(field);
        }
    }

    [Test]
    public async Task APayslipWithAPackageCannotAlsoHaveAnHourlyRateUntilItIsStopped()
    {
        await using Setup setup = await SetupAsync();
        KeyValuePair<string, string>[] package = [new("month", "0"), new("package", "50000"), new("cash", $"{setup.Wages}")];
        (await setup.PostFormAsync("/package", package)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        IHtmlDocument refused = await (await setup.SetUpAsync()).DocumentAsync();
        IHtmlDocument page = await setup.PageAsync("?pay=hourly");
        (await setup.PostFormAsync("/pay/stop")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        HttpResponseMessage setUp = await setup.SetUpAsync();
        IHtmlDocument otherWay = await (await setup.PostFormAsync("/package", package)).DocumentAsync();
        IHtmlDocument packagePage = await setup.PageAsync("?pay=package");
        IHtmlDocument typed = await setup.PageAsync("?pay=typed");
        HttpResponseMessage stopped = await setup.PostFormAsync("/pay/stop");

        refused.ByTestId("hourly-form-error").TextContent.ShouldContain("worked out from its package");
        page.ByTestId("hourly-empty").TextContent.ShouldContain("stop that first");
        page.FindByTestId("hourly-set-up").ShouldBeNull();
        setUp.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        otherWay.ByTestId("package-form-error").TextContent.ShouldContain("worked out from its hourly rate");
        packagePage.FindByTestId("package-set-up").ShouldBeNull();
        typed.ByTestId("budget-pay-typed").TextContent.ShouldContain("hourly rate and the hours");
        Toast(stopped).ShouldBe("The payslip's lines keep what they plan, as typed amounts. The net pay stays the same.");
        NetPay(await setup.PageAsync())[2..].ShouldAllBe(net => net == 24_000m);
    }

    [Test]
    public async Task ThePayTakesNoTypedAmountsAndCanMoveToAnotherLine()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        HttpResponseMessage commit = await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/commits", new CommitRequest(4, [new LineAmountDto(setup.Wages, 1m)]), Cancellation);
        IHtmlDocument form = await setup.GetAsync("/hourly/edit");
        HttpResponseMessage moved = await setup.PostFormAsync("/hourly", [new("line", "new"), new("lineName", "Consulting")]);
        IHtmlDocument page = await setup.PageAsync();

        commit.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await commit.Content.ReadAsStringAsync(Cancellation)).ShouldContain("Budget.LineFollowsHourlyRate");
        form.FindByTestId("hourly-input-rate").ShouldBeNull();
        form.ByTestId("hourly-notice").TextContent.ShouldContain("Wages keeps what it plans");
        Toast(moved).ShouldStartWith("Saved the line for the pay.");
        page.ByTestId("hourly-line-name").TextContent.Trim().ShouldBe("Consulting");
        NetPay(page)[2].ShouldBe(48_000m);
    }

    [Test]
    public async Task FivePaymentsInAMonthAreAddedUpBesideThePlan()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();
        Guid netPay = setup.Payslip.NetPay.Id;

        foreach (int day in new[] { 1, 8, 15, 22, 29 })
        {
            await setup.PostAsync<JsonElement>(
                "payments",
                new RecordPaymentRequest(PaymentKind.IncomePayment, new DateOnly(setup.Year, 5, day), 4_900m, setup.Payslip.OwnerId, null, [new PaymentSplitRequest(netPay, null, 4_900m)]));
        }

        PlanDto plan = (await setup.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{setup.Year}/plan", Json, Cancellation))!;
        PlanLineDto line = plan.Categories.SelectMany(category => category.Lines).Single(l => l.Id == netPay);

        line.Months[4].ShouldBe(24_000m);
        line.Actuals![4].ShouldBe(24_500m);
        line.StandIns![4].ShouldBeFalse();
    }

    [Test]
    public async Task NextYearStartsWithDecembersRateAndEachMonthsHours()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();
        await setup.TypeRateAsync("5", "420");
        await setup.SaveHoursAsync((3, "64"));

        (await setup.Client.PostAsJsonAsync($"/api/budgets/{setup.Year}/copy", new { }, Cancellation)).EnsureSuccessStatusCode();
        Guid next = await setup.PayslipIdAsync(setup.Year + 1);
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets/{setup.Year + 1}/payslips/{next}/pay", Cancellation)).DocumentAsync();

        page.ByTestId("hourly-typed-amount").TextContent.Trim().ShouldBe($"{MoneyFormat.Rand(420m)} an hour");
        page.ByTestId("hourly-typed-from").TextContent.Trim().ShouldBe($"from December {setup.Year}");
        Hours(page).ShouldBe(["80", "80", "64", .. Enumerable.Repeat("80", 9)]);
        NetPay(page).ShouldBe([25_200m, 25_200m, 20_160m, .. Enumerable.Repeat(25_200m, 9)]);
    }

    [Test]
    public async Task ReadersSeeTheHoursWithoutFieldsAndCannotChangeThem()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(BudgetOn, MidMarch(setup.Year), role: "Menlo.Reader");
        using HttpClient reader = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await reader.GetAsync($"{setup.PayslipUrl}/pay", Cancellation)).DocumentAsync();

        page.QuerySelectorAll("[data-testid='hours-over']").Length.ShouldBe(12);
        foreach (string control in new[] { "hourly-type", "hourly-change", "hours-form", "hours-fill-form" })
        {
            page.FindByTestId(control).ShouldBeNull(control);
        }

        foreach (string address in new[] { "/hourly", "/hourly/rates", "/hourly/rates/5/remove", "/hourly/hours" })
        {
            (await reader.HtmxAsync(HttpMethod.Post, $"{setup.PayslipUrl}{address}", [])).StatusCode.ShouldBe(HttpStatusCode.Forbidden, address);
        }
    }

    [Test]
    public async Task AProposalCannotHoldAnHourlyRate()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();
        ProposalDto proposal = await setup.PostAsync<ProposalDto>("proposals", new CreateProposalRequest("Raise"));
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();

        (await (await setup.SetUpAsync()).DocumentAsync()).ByTestId("hourly-form-error").TextContent.ShouldContain("Stop working on Raise");
        (await (await setup.TypeRateAsync("5", "420")).DocumentAsync()).ByTestId("type-rate-form-error").TextContent.ShouldContain("Stop working on Raise");
        (await (await setup.SaveHoursAsync((5, "1"))).DocumentAsync()).ByTestId("hours-form-error").TextContent.ShouldContain("Stop working on Raise");
        Toast(await setup.PostFormAsync("/hourly/rates/5/remove")).ShouldContain("Stop working on Raise");
        NetPay(await setup.PageAsync("?pay=hourly"))[2..].ShouldAllBe(net => net == 24_000m);
    }

    [Test]
    public async Task AnHourlyRateOrAPayslipThatIsNotThereIsSaidInAToast()
    {
        await using Setup setup = await SetupAsync();
        string gone = $"/budgets/{setup.Year}/payslips/{Guid.NewGuid()}";

        foreach ((HttpMethod method, string address) in new[]
        {
            (HttpMethod.Get, "/hourly/edit"), (HttpMethod.Post, "/hourly"), (HttpMethod.Get, "/hourly/rates/new"), (HttpMethod.Post, "/hourly/rates"),
            (HttpMethod.Post, "/hourly/rates/5/remove"), (HttpMethod.Get, "/hourly/hours/fill"), (HttpMethod.Post, "/hourly/hours")
        })
        {
            HttpResponseMessage response = await setup.Client.HtmxAsync(method, gone + address, method == HttpMethod.Post ? [] : null);
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, address);
            response.Triggers().ShouldContain("mnl:toast");
        }

        Toast(await setup.TypeRateAsync("5", "1")).ShouldBe("The payslip has no hourly rate.");
        Toast(await setup.SaveHoursAsync()).ShouldBe("The payslip has no hourly rate.");
    }

    private static KeyValuePair<string, string>[] Form(string month, string rate, string hours, string line) =>
        [new("month", month), new("rate", rate), new("hours", hours), new("line", line), new("lineName", " ")];

    private static List<string> Hours(IHtmlDocument page) =>
    [
        .. Enumerable.Range(1, 12).Select(month => page.ByTestId($"hours-{month}"))
            .Select(field => field is IHtmlInputElement input ? input.Value : field.TextContent.Trim())
    ];

    private static List<decimal> NetPay(IHtmlDocument page) =>
    [
        .. page.QuerySelectorAll("[data-testid='budget-pay-net']").Select(cell =>
            MoneyFormat.TryParse(cell.TextContent.Replace("R", string.Empty), out decimal amount) ? amount : throw new InvalidOperationException(cell.TextContent))
    ];

    private static string Toast(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!;
    }

    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.NextWithTheYearAfter();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MidMarch(year));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services, externalId: $"external-{Guid.NewGuid():N}", email: $"member-{Guid.NewGuid():N}@menlo.app", displayName: "Payslip Member");
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        Setup setup = new(factory, client, year);
        Guid category = (await setup.PostAsync<CategoryDto>("categories", new AddCategoryRequest("Payslips"))).Id;
        setup.Payslip = await setup.PostAsync<PayslipDto>("payslips", new CreatePayslipRequest(member.Id.Value, "Consulting", category));
        setup.Wages = await setup.AddLineAsync("Wages", PayslipKind.Earning);
        Guid tax = await setup.AddLineAsync("PAYE", PayslipKind.Tax);
        await setup.PostAsync<JsonElement>("commits", new CommitRequest(3, [new LineAmountDto(setup.Wages, 10_000m)]));
        (await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/lines/{tax}", new { percentage = new { rate = 25m, basePayslipId = setup.Payslip.Id } }, Cancellation)).EnsureSuccessStatusCode();
        return setup;
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public PayslipDto Payslip { get; set; } = null!;

        public Guid Wages { get; set; }

        public string PayslipUrl => $"/budgets/{year}/payslips/{Payslip.Id}";

        public async Task<IHtmlDocument> PageAsync(string query = "")
        {
            HttpResponseMessage response = await client.GetAsync($"{PayslipUrl}/pay{query}", Cancellation);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return await response.DocumentAsync();
        }

        public async Task<IHtmlDocument> GridAsync(string query) =>
            await (await client.GetAsync($"/budgets?year={year}&open=all{query}", Cancellation)).DocumentAsync();

        public async Task<IHtmlDocument> GetAsync(string address) =>
            await (await client.HtmxAsync(HttpMethod.Get, PayslipUrl + address)).DocumentAsync();

        public Task<HttpResponseMessage> PostFormAsync(string address, KeyValuePair<string, string>[]? form = null) =>
            client.HtmxAsync(HttpMethod.Post, PayslipUrl + address, form ?? []);

        public Task<HttpResponseMessage> SetUpAsync() => PostFormAsync("/hourly", Form("0", "400.00", "80", $"{Wages}"));

        public Task<HttpResponseMessage> TypeRateAsync(string month, string rate) =>
            PostFormAsync("/hourly/rates", [new("month", month), new("rate", rate)]);

        /// <summary>Saves 80 hours in every open month, but for the ones given.</summary>
        public Task<HttpResponseMessage> SaveHoursAsync(params (int Month, string Hours)[] given)
        {
            Dictionary<int, string> hours = Enumerable.Range(3, 10).ToDictionary(month => month, _ => "80");
            foreach ((int month, string typed) in given)
            {
                hours[month] = typed;
            }

            return PostFormAsync("/hourly/hours", [.. hours.Select(month => KeyValuePair.Create($"hours-{month.Key}", month.Value))]);
        }

        public async Task<Guid> PayslipIdAsync(int of)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<PayslipHandlers>().ListAsync(of, Cancellation))!.Single().Payslip.Id;
        }

        public async Task<Guid> AddLineAsync(string name, PayslipKind kind) => (await PostAsync<LineDto>(
            "lines",
            new AddLineRequest(
                Payslip.NetPay.CategoryId,
                name,
                kind == PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense,
                LineType.Fixed,
                null,
                null,
                PayslipId: Payslip.Id,
                PayslipKind: kind))).Id;

        public async Task<T> PostAsync<T>(string path, object body)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/{path}", body, Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<T>(Json, Cancellation))!;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
