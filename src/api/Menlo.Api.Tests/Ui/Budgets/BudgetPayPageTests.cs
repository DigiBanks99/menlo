using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// A payslip's page and its known taxes, against a real PostgreSQL database. It is January of the budget's year. The
/// payslip earns R45 000 in cash and R4 500 in allowance, the company adds R2 000 and R1 000 comes off before tax, so
/// R50 500 is taxable. Its tax starts at 30% of its gross.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPayPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task APayslipWithAFlatPercentagePlansWhatItPlannedBefore()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync();

        ItShouldNameThePayslipAndItsMember();
        ItShouldShowThePercentage();
        ItShouldPlanThePercentageOfTheGross();
        await ItShouldBeOpenedFromThePayslipListAsync();

        void ItShouldNameThePayslipAndItsMember()
        {
            page.ByTestId("budget-pay-title").TextContent.Trim().ShouldBe("Main job");
            page.ByTestId("budget-pay-owner").TextContent.Trim().ShouldBe(setup.MemberName);
        }

        void ItShouldShowThePercentage()
        {
            page.ByTestId("budget-pay-percentage").TextContent.ShouldContain("30% of Main job gross");
            page.ByTestId("budget-pay-adjust").GetAttribute("hx-get").ShouldNotBeNullOrEmpty();
            page.FindByTestId("known-tax-add").ShouldBeNull();
        }

        void ItShouldPlanThePercentageOfTheGross() =>
            Months(page).ShouldAllBe(month => month == new Month(50_500m, 14_850m, 33_650m));

        async Task ItShouldBeOpenedFromThePayslipListAsync() =>
            (await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&panel=year", Cancellation)).DocumentAsync())
                .QuerySelectorAll("a[data-testid='payslip-tools-name']")
                .ShouldHaveSingleItem().GetAttribute("href").ShouldBe($"{setup.PayslipUrl}/pay");
    }

    [Test]
    public async Task AKnownTaxPlansTheTaxAndTheNetPayAndSaysWhatTheNetPayBecomes()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage added = await setup.AddTaxAsync(month: "0", tax: "15 000.00", taxable: "48 500.00", rate: "40");
        IHtmlDocument page = await setup.PageAsync();
        IHtmlDocument percentage = await setup.PageAsync("?way=percentage");

        ItShouldSaySo();
        ItShouldListTheKnownTax();
        ItShouldPlanTheTaxAndTheNetPay();
        ItShouldSayWhatToDoToUseAPercentageAgain();
        await ItShouldMarkTheTaxWithAWInTheGridAsync();

        void ItShouldSaySo()
        {
            added.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            added.Triggers().ShouldContain("budget-changed");
            Toast(added).ShouldBe(
                $"Saved the tax of December {setup.Year - 1}. Net pay becomes {MoneyFormat.Rand(32_700m)} from January {setup.Year}, {MoneyFormat.Rand(950m)} less than before.");
        }

        void ItShouldListTheKnownTax()
        {
            IElement known = page.QuerySelectorAll("[data-testid='known-tax']").ShouldHaveSingleItem();
            known.ByTestId("known-tax-month").TextContent.Trim().ShouldBe($"December {setup.Year - 1}");
            known.ByTestId("known-tax-tax").TextContent.Trim().ShouldBe(MoneyFormat.Rand(15_000m));
            known.ByTestId("known-tax-taxable").TextContent.Trim().ShouldBe($"on {MoneyFormat.Rand(48_500m)}");
            known.ByTestId("known-tax-rate").TextContent.Trim().ShouldBe("top rate 40%");
        }

        void ItShouldPlanTheTaxAndTheNetPay() =>
            Months(page).ShouldAllBe(month => month == new Month(50_500m, 15_800m, 32_700m));

        void ItShouldSayWhatToDoToUseAPercentageAgain()
        {
            percentage.ByTestId("budget-pay-note").TextContent.Trim().ShouldBe("To use a percentage instead, remove every known tax first.");
            percentage.FindByTestId("budget-pay-adjust").ShouldBeNull();
        }

        async Task ItShouldMarkTheTaxWithAWInTheGridAsync() =>
            (await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync())
                .QuerySelectorAll("[data-testid='budget-line-layer']").Select(letter => letter.TextContent.Trim()).ShouldContain("W");
    }

    [Test]
    public async Task AChangeInTheCashMovesTheTaxByTheTopRateAndALaterKnownTaxLeavesEarlierMonths()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTaxAsync("0", "15000", "50500", "40");

        await setup.PostAsync<JsonElement>("commits", new CommitRequest(6, [new LineAmountDto(setup.Cash, 46_000m)]));
        List<Month> raised = Months(await setup.PageAsync());
        await setup.AddTaxAsync("3", "16000", "50500", "45");
        List<Month> later = Months(await setup.PageAsync());

        raised.Select(month => month.Tax).ShouldBe([.. Enumerable.Repeat(15_000m, 5), .. Enumerable.Repeat(15_400m, 7)]);
        later.Select(month => month.Tax).ShouldBe([15_000m, 15_000m, 16_000m, 16_000m, 16_000m, .. Enumerable.Repeat(16_450m, 7)]);
    }

    [Test]
    public async Task TurningOffTaxedChangesTheTaxableEarningsAndTheTaxAndNotTheRestOfTheNetPay()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTaxAsync("0", "15000", "48500", "40");

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Contribution}/edit")).DocumentAsync();
        ((IHtmlInputElement)form.ByTestId("line-is-taxed")).IsChecked.ShouldBeTrue();
        await setup.EditAsync(setup.Contribution, new EditLineRequest(IsTaxed: false));

        Months(await setup.PageAsync()).ShouldAllBe(month => month == new Month(48_500m, 15_000m, 33_500m));
        IHtmlDocument after = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Contribution}/edit")).DocumentAsync();
        ((IHtmlInputElement)after.ByTestId("line-is-taxed")).IsChecked.ShouldBeFalse();
    }

    [Test]
    public async Task RemovingTheLastKnownTaxKeepsWhatTheLinePlansAsTypedAmounts()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTaxAsync("0", "15000", "48500", "40");
        IElement button = (await setup.PageAsync()).ByTestId("known-tax-remove");

        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Post, button.GetAttribute("hx-post")!, []);
        HttpResponseMessage again = await setup.Client.HtmxAsync(HttpMethod.Post, button.GetAttribute("hx-post")!, []);
        IHtmlDocument page = await setup.PageAsync("?way=known");
        await setup.PostAsync<JsonElement>("commits", new CommitRequest(1, [new LineAmountDto(setup.Tax, 15_900m)]));

        button.GetAttribute("hx-confirm").ShouldBe($"Remove the known tax of December {setup.Year - 1}? The tax keeps what it plans, as typed amounts.");
        Toast(removed).ShouldBe($"Removed the tax of December {setup.Year - 1}. The net pay stays the same.");
        Toast(again).ShouldNotBeEmpty();
        page.ByTestId("budget-pay-empty");
        Months(page).ShouldAllBe(month => month.Tax == 15_800m);
        (await setup.PageAsync()).ByTestId("budget-pay-follows").TextContent.Trim().ShouldBe("Typed amounts");
        Months(await setup.PageAsync()).ShouldAllBe(month => month.Tax == 15_900m);
    }

    [Test]
    public async Task YearCopyCarriesTheLatestKnownTaxAndOffersLastDecembersTaxableEarnings()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTaxAsync("0", "15000", "50500", "40");
        await setup.AddTaxAsync("3", "16000", "50500", "45");
        HttpResponseMessage copied = await setup.Client.PostAsync($"/api/budgets/{setup.Year}/copy", null, Cancellation);
        copied.EnsureSuccessStatusCode();
        IHtmlDocument yearTools = await (await setup.Client.GetAsync($"/budgets?year={setup.Year + 1}&panel=year", Cancellation)).DocumentAsync();
        string url = yearTools.ByTestId("payslip-tools-name").GetAttribute("href")![..^"/pay".Length];

        IHtmlDocument page = await (await setup.Client.GetAsync($"{url}/pay", Cancellation)).DocumentAsync();
        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"{url}/tax/new")).DocumentAsync();

        page.QuerySelectorAll("[data-testid='known-tax']").ShouldHaveSingleItem()
            .ByTestId("known-tax-month").TextContent.Trim().ShouldBe($"December {setup.Year}");
        Months(page).ShouldAllBe(month => month.Tax == 16_000m);
        ((IHtmlSelectElement)form.ByTestId("known-tax-input-month")).Value.ShouldBe("0");
        MoneyOf(((IHtmlInputElement)form.ByTestId("known-tax-input-taxable")).Value).ShouldBe(50_500m);
    }

    [Test]
    public async Task TheFormStartsWithWhatMenloPlannedAndSaysWhatGoes()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument form = await setup.FormAsync();
        IHtmlDocument june = await setup.FormAsync("?month=6");
        IHtmlDocument december = await setup.FormAsync("?month=0");
        await setup.AddTaxAsync("0", "15000", "48500", "40");
        IHtmlDocument second = await setup.FormAsync();

        IHtmlSelectElement months = (IHtmlSelectElement)form.ByTestId("known-tax-input-month");
        months.Value.ShouldBe("1");
        months.Options.Length.ShouldBe(13);
        months.Options[0].TextContent.Trim().ShouldBe($"December {setup.Year - 1}");
        MoneyOf(((IHtmlInputElement)form.ByTestId("known-tax-input-taxable")).Value).ShouldBe(50_500m);
        ((IHtmlSelectElement)june.ByTestId("known-tax-input-month")).Value.ShouldBe("6");
        ((IHtmlInputElement)december.ByTestId("known-tax-input-taxable")).Value.ShouldBeEmpty();
        form.ByTestId("known-tax-notice").TextContent.Trim()
            .ShouldBe($"The tax line's percentage and typed changes go from January {setup.Year} on. An amount set for only one month stays.");
        form.FindByTestId("known-tax-input-line").ShouldBeNull();
        second.FindByTestId("known-tax-notice").ShouldBeNull();
    }

    [Test]
    [Arguments("13", "15000", "48500", "40", "known-tax-month")]
    [Arguments("0", "", "48500", "40", "known-tax-tax")]
    [Arguments("0", "-1", "48500", "40", "known-tax-tax")]
    [Arguments("0", "15000", "lots", "40", "known-tax-taxable")]
    [Arguments("0", "15000", "48500", "101", "known-tax-rate")]
    [Arguments("0", "15000", "48500", "40.12345", "known-tax-rate")]
    [Arguments("0", "15000", "48500", "", "known-tax-rate")]
    public async Task AFieldThatIsWrongIsRefusedAndKeepsWhatWasTyped(string month, string tax, string taxable, string rate, string field)
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage refused = await setup.AddTaxAsync(month, tax, taxable, rate);

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        IHtmlDocument form = await refused.DocumentAsync();
        form.QuerySelectorAll("[data-testid^='error-']").ShouldHaveSingleItem().GetAttribute("data-testid").ShouldBe($"error-{field}");
        ((IHtmlInputElement)form.ByTestId("known-tax-input-tax")).Value.ShouldBe(tax);
        ((IHtmlInputElement)form.ByTestId("known-tax-input-rate")).Value.ShouldBe(rate);
    }

    [Test]
    public async Task WithSeveralTaxLinesTheFormAsksWhichOne()
    {
        await using Setup setup = await SetupAsync();
        Guid second = await setup.AddLineAsync("Second tax", PayslipKind.Tax);

        IHtmlDocument form = await setup.FormAsync();
        HttpResponseMessage unchosen = await setup.AddTaxAsync("0", "15000", "50500", "40");
        HttpResponseMessage chosen = await setup.AddTaxAsync("0", "15000", "50500", "40", second.ToString());

        ((IHtmlSelectElement)form.ByTestId("known-tax-input-line")).Options.Select(option => option.TextContent.Trim())
            .ShouldBe(["Choose a tax line", "PAYE", "Second tax"]);
        unchosen.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await unchosen.DocumentAsync()).ByTestId("error-known-tax-line").TextContent.Trim().ShouldBe("Choose which tax line it is for.");
        chosen.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Months(await setup.PageAsync()).ShouldAllBe(month => month.Tax == 14_850m + 15_000m);
        (await setup.FormAsync()).FindByTestId("known-tax-input-line").ShouldBeNull();
    }

    [Test]
    public async Task ALoopIsRefusedOnTheForm()
    {
        await using Setup setup = await SetupAsync();
        await setup.EditAsync(setup.Tax, new EditLineRequest(Percentage: new PercentageValue(30m, BaseLineId: setup.Cash)));
        await setup.EditAsync(setup.Allowance, new EditLineRequest(Percentage: new PercentageValue(10m, BaseLineId: setup.Tax)));

        HttpResponseMessage refused = await setup.AddTaxAsync("0", "15000", "50500", "40");

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await refused.DocumentAsync()).ByTestId("known-tax-form-error").TextContent.Trim().ShouldNotBeEmpty();
    }

    [Test]
    public async Task TheApiRefusesTypedAmountsAndAPercentageOnTheTaxLineAndSaysWhy()
    {
        await using Setup setup = await SetupAsync();
        ProposalDto proposal = await setup.PostAsync<ProposalDto>("proposals", new CreateProposalRequest("Raise"));
        await setup.AddTaxAsync("0", "15000", "50500", "40");
        string api = $"/api/budgets/{setup.Year}";

        HttpResponseMessage[] refused =
        [
            await setup.Client.PostAsJsonAsync($"{api}/commits", new CommitRequest(1, [new LineAmountDto(setup.Tax, 1m)]), Cancellation),
            await setup.Client.PatchAsJsonAsync($"{api}/lines/{setup.Tax}", new EditLineRequest(Percentage: new PercentageValue(30m, BaseLineId: setup.Cash)), Cancellation),
            await setup.Client.PostAsJsonAsync($"{api}/lines/{setup.Tax}/yearly-changes", new YearlyChangeRequest(6, 10m, null), Cancellation),
            await setup.Client.PostAsJsonAsync($"{api}/lines/{setup.Tax}/seasonal-variations", new SeasonalVariationRequest([6], 10m, null), Cancellation),
            await setup.Client.PostAsJsonAsync(
                $"{api}/proposals/{proposal.Id}/changes", new StageProposalChangeRequest(ProposalChangeKind.DatedChange, setup.Tax, 6, 1m), Json, Cancellation)
        ];

        foreach (HttpResponseMessage response in refused)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
            (await response.Content.ReadAsStringAsync(Cancellation)).ShouldContain("last known tax");
        }

        Months(await setup.PageAsync()).ShouldAllBe(month => month.Tax == 15_000m);
    }

    [Test]
    public async Task TheTaxLinesAdjustPanelOffersNoTypedAmountsNorAPercentage()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTaxAsync("0", "15000", "50500", "40");

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Tax}/adjust")).DocumentAsync();

        string?[] actions = [.. panel.QuerySelectorAll("[data-testid^='adjust-action-']").Select(action => action.GetAttribute("data-testid"))];
        actions.ShouldContain("adjust-action-one-month");
        actions.ShouldNotContain("adjust-action-from-month");
        actions.ShouldNotContain("adjust-action-percentage");
    }

    [Test]
    public async Task AProposalCannotHoldAKnownTax()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTaxAsync("0", "15000", "50500", "40");
        ProposalDto proposal = await setup.PostAsync<ProposalDto>("proposals", new CreateProposalRequest("Raise"));
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();

        HttpResponseMessage added = await setup.AddTaxAsync("3", "16000", "50500", "40");
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Post, $"{setup.PayslipUrl}/tax/0/remove", []);

        added.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await added.DocumentAsync()).ByTestId("known-tax-form-error").TextContent.ShouldContain("Raise");
        Toast(removed).ShouldContain("Raise");
        (await setup.PageAsync()).QuerySelectorAll("[data-testid='known-tax']").Length.ShouldBe(1);
    }

    [Test]
    public async Task SomeoneWhoCanOnlyViewSeesThePageWithoutButtonsAndIsRefused()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddTaxAsync("0", "15000", "50500", "40");
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(BudgetOn, MidJanuary(setup.Year), role: "Menlo.Reader");
        using HttpClient reader = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage page = await reader.GetAsync($"{setup.PayslipUrl}/pay", Cancellation);

        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await page.DocumentAsync()).ByTestId("budget-pay").QuerySelectorAll("button").ShouldBeEmpty();
        (await reader.HtmxAsync(HttpMethod.Get, $"{setup.PayslipUrl}/tax/new")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await reader.HtmxAsync(HttpMethod.Post, $"{setup.PayslipUrl}/tax", TaxForm("3", "1", "1", "40"))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await reader.HtmxAsync(HttpMethod.Post, $"{setup.PayslipUrl}/tax/0/remove", [])).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        Months(await setup.PageAsync()).ShouldAllBe(month => month.Tax == 15_000m);
    }

    [Test]
    public async Task APayslipThatIsNotThereIsNotFound()
    {
        await using Setup setup = await SetupAsync();
        string gone = $"/budgets/{setup.Year}/payslips/{Guid.NewGuid()}";

        (await setup.Client.GetAsync($"{gone}/pay", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await setup.Client.GetAsync($"/budgets/1999/payslips/{Guid.NewGuid()}/pay", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        Toast(await setup.Client.HtmxAsync(HttpMethod.Get, $"{gone}/tax/new")).ShouldNotBeEmpty();
        Toast(await setup.Client.HtmxAsync(HttpMethod.Post, $"{gone}/tax", TaxForm("0", "1", "1", "40"))).ShouldNotBeEmpty();
        Toast(await setup.Client.HtmxAsync(HttpMethod.Post, $"{gone}/tax/0/remove", [])).ShouldNotBeEmpty();
    }

    [Test]
    public async Task APayslipWithoutATaxLineSaysToAddOne()
    {
        await using Setup setup = await SetupAsync();
        (await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/lines/{setup.Tax}?confirm=true&confirmPercentages=true", Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await setup.PageAsync("?way=known");

        page.ByTestId("budget-pay-no-tax-line").TextContent.ShouldContain("This payslip has no tax line.");
        page.FindByTestId("known-tax-add").ShouldBeNull();
    }

    private static DateTimeOffset MidJanuary(int year) => new(year, 1, 15, 10, 0, 0, TimeSpan.Zero);

    private static decimal MoneyOf(string text)
    {
        MoneyFormat.TryParse(text.Replace("R", string.Empty, StringComparison.Ordinal), out decimal amount).ShouldBeTrue(text);
        return amount;
    }

    private static List<Month> Months(IHtmlDocument page)
    {
        List<Month> months =
        [
            .. page.QuerySelectorAll("[data-testid='budget-pay-month']").Select(row => new Month(
                MoneyOf(row.ByTestId("budget-pay-taxable").TextContent),
                MoneyOf(row.ByTestId("budget-pay-tax").TextContent),
                MoneyOf(row.ByTestId("budget-pay-net").TextContent)))
        ];
        months.Count.ShouldBe(12);
        return months;
    }

    private static string Toast(HttpResponseMessage response)
    {
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        return triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString()!;
    }

    private static KeyValuePair<string, string>[] TaxForm(string month, string tax, string taxable, string rate, string line = "") =>
        [new("month", month), new("tax", tax), new("taxableIncome", taxable), new("topRate", rate), new("lineId", line)];

    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.NextWithTheYearAfter();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MidJanuary(year));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string name = $"Payslip Member {Guid.NewGuid():N}";
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services, externalId: $"external-{Guid.NewGuid():N}", email: $"member-{Guid.NewGuid():N}@menlo.app", displayName: name);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        Setup setup = new(factory, client, year) { MemberName = name };
        Guid category = (await setup.PostAsync<CategoryDto>("categories", new AddCategoryRequest("Payslips"))).Id;
        setup.Payslip = await setup.PostAsync<PayslipDto>("payslips", new CreatePayslipRequest(member.Id.Value, "Main job", category));
        setup.Cash = await setup.AddLineAsync("Cash", PayslipKind.Earning);
        setup.Allowance = await setup.AddLineAsync("Allowance", PayslipKind.Earning);
        setup.Contribution = await setup.AddLineAsync("Company medical", PayslipKind.CompanyContribution);
        Guid pension = await setup.AddLineAsync("Pension", PayslipKind.DeductionBeforeTax);
        setup.Tax = await setup.AddLineAsync("PAYE", PayslipKind.Tax);
        await setup.PostAsync<JsonElement>(
            "commits",
            new CommitRequest(
                1,
                [
                    new LineAmountDto(setup.Cash, 45_000m),
                    new LineAmountDto(setup.Allowance, 4_500m),
                    new LineAmountDto(setup.Contribution, 2_000m),
                    new LineAmountDto(pension, 1_000m)
                ]));
        await setup.EditAsync(setup.Tax, new EditLineRequest(Percentage: new PercentageValue(30m, BasePayslipId: setup.Payslip.Id)));
        return setup;
    }

    private sealed record Month(decimal Taxable, decimal Tax, decimal NetPay);

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public required string MemberName { get; init; }

        public PayslipDto Payslip { get; set; } = null!;

        public Guid Cash { get; set; }

        public Guid Allowance { get; set; }

        public Guid Contribution { get; set; }

        public Guid Tax { get; set; }

        public string PayslipUrl => $"/budgets/{year}/payslips/{Payslip.Id}";

        public async Task<IHtmlDocument> PageAsync(string query = "")
        {
            HttpResponseMessage response = await client.GetAsync($"{PayslipUrl}/pay{query}", Cancellation);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return await response.DocumentAsync();
        }

        public async Task<IHtmlDocument> FormAsync(string query = "") =>
            await (await client.HtmxAsync(HttpMethod.Get, $"{PayslipUrl}/tax/new{query}")).DocumentAsync();

        public Task<HttpResponseMessage> AddTaxAsync(string month, string tax, string taxable, string rate, string line = "") =>
            client.HtmxAsync(HttpMethod.Post, $"{PayslipUrl}/tax", TaxForm(month, tax, taxable, rate, line));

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

        public async Task EditAsync(Guid line, EditLineRequest edit) =>
            (await client.PatchAsJsonAsync($"/api/budgets/{year}/lines/{line}", edit, Cancellation)).EnsureSuccessStatusCode();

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
