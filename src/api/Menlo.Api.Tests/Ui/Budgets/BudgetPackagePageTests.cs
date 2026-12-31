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
/// A payslip's package on its page, against a real PostgreSQL database. It is March of the budget's year. The payslip
/// earns R40 000 in cash and R1 000 in allowance, the company adds R2 000 to a provident fund that isn't taxed, R4 000 of
/// medical aid comes off after tax, and in December the tax was R15 000 on R48 500 with a top rate of 40%.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPackagePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task APayslipWithoutAPackageKeepsItsTypedAmountsAndOffersToSetOneUp()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument typed = await setup.PageAsync();
        IHtmlDocument package = await setup.PageAsync("?pay=package");

        typed.ByTestId("budget-pay-typed").TextContent.ShouldContain("on the budget page");
        typed.FindByTestId("package-stop").ShouldBeNull();
        NetPay(typed).ShouldBe([0m, 0m, .. Enumerable.Repeat(40_000m + 1_000m - 4_000m - 12_000m, 10)]);
        package.ByTestId("package-empty").TextContent.ShouldContain("total package");
        package.ByTestId("package-set-up").GetAttribute("hx-get").ShouldBe($"{setup.PayslipUrl}/package/edit");
        package.QuerySelectorAll("[data-testid='budget-pay-way'] a").ShouldAllBe(link => link.GetAttribute("href")!.EndsWith("pay=package"));
    }

    [Test]
    public async Task TheFormStartsWithThisMonthAndOffersThePayslipsOwnLines()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument form = await setup.GetAsync("/package/edit");

        Selected(form, "package-input-month").ShouldBe("3");
        Options(form, "package-input-cash").ShouldBe(["Choose a line", "Allowance", "Cash", "A new line"]);
        form.QuerySelectorAll("[data-mnl-rows-list] [data-testid='package-fund-row']").ShouldHaveSingleItem();
        Options(form, "package-fund-line").ShouldBe(["A new line", "Provident fund"]);
        form.ByTestId("package-notice").TextContent.ShouldContain($"From March {setup.Year} on");
    }

    [Test]
    public async Task SettingUpWithOldAndNewLinesPlansTheCashTheTaxAndTheNetPayAndLosesNothing()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage saved = await setup.SetUpAsync();
        IHtmlDocument page = await setup.PageAsync();

        ItShouldSaySo();
        ItShouldShowThePackage();
        await ItShouldKeepTheLinesAsync();
        await ItShouldMarkThemWithAWInTheGridAsync();

        void ItShouldSaySo()
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            saved.Triggers().ShouldContain("budget-changed");
            Toast(saved).ShouldBe(
                $"Set up the package. Net pay becomes {MoneyFormat.Rand(29_340m)} from March {setup.Year}, {MoneyFormat.Rand(4_340m)} more than before.");
        }

        void ItShouldShowThePackage()
        {
            page.ByTestId("package-typed-amount").TextContent.Trim().ShouldBe(MoneyFormat.Rand(50_000m));
            page.ByTestId("package-typed-from").TextContent.Trim().ShouldBe($"from December {setup.Year - 1}");
            page.FindByTestId("package-typed-remove").ShouldBeNull();
            page.ByTestId("package-month").TextContent.ShouldEndWith($"March {setup.Year}");
            page.QuerySelectorAll("[data-testid='package-fund']").Select(fund => (
                fund.ByTestId("package-fund-name").TextContent.Trim(),
                fund.ByTestId("package-fund-share").TextContent.Trim(),
                fund.ByTestId("package-fund-amount").TextContent.Trim())).ShouldBe(
                [
                    ("Provident fund", "5%, not taxed", MoneyFormat.Rand(2_500m)),
                    ("Disability", "0.3%", MoneyFormat.Rand(150m)),
                    ("Funeral", "fixed", MoneyFormat.Rand(10m))
                ]);
            page.ByTestId("package-cash-amount").TextContent.Trim().ShouldBe(MoneyFormat.Rand(47_340m));
            NetPay(page).ShouldBe([0m, 0m, .. Enumerable.Repeat(29_340m, 10)]);
        }

        async Task ItShouldKeepTheLinesAsync()
        {
            PayslipLinesDto payslip = await setup.PayslipAsync();
            LineDto cash = payslip.Lines.Single(line => line.Name == "Cash");
            cash.Id.ShouldBe(setup.Cash);
            payslip.Lines.Single(line => line.Name == "Provident fund").Id.ShouldBe(setup.Provident);
            foreach (string name in new[] { "Disability", "Funeral" })
            {
                LineDto made = payslip.Lines.Single(line => line.Name == name);
                made.CategoryId.ShouldBe(cash.CategoryId);
                made.IsTaxed.ShouldBeTrue();
                made.PayslipKind.ShouldBe(PayslipKind.CompanyContribution);
            }
        }

        async Task ItShouldMarkThemWithAWInTheGridAsync() =>
            (await setup.GridAsync()).QuerySelectorAll("[data-testid='budget-line-layer']")
                .Count(letter => letter.TextContent.Trim() == "W").ShouldBeGreaterThanOrEqualTo(5);
    }

    [Test]
    public async Task ARealPackageCountsFromItsMonthShowsTheDifferenceFirstAndCanBeRemoved()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        IHtmlDocument blank = await setup.GetAsync("/package/amounts/new");
        IHtmlDocument compared = await setup.GetAsync("/package/amounts/new?month=5&package=52%20490.00");
        HttpResponseMessage typed = await setup.TypeAsync("5", "52 490.00");
        IHtmlDocument page = await setup.PageAsync();
        HttpResponseMessage removed = await setup.PostFormAsync("/package/amounts/5/remove");

        blank.ByTestId("type-package-compare").TextContent.Trim().ShouldBe($"Menlo has {MoneyFormat.Rand(50_000m)} for March {setup.Year}.");
        blank.ByTestId("type-package-tax").GetAttribute("hx-get").ShouldBe($"{setup.PayslipUrl}/tax/new");
        compared.ByTestId("type-package-compare").TextContent.Trim()
            .ShouldBe($"Menlo has {MoneyFormat.Rand(50_000m)} for May {setup.Year}. Yours is {MoneyFormat.Rand(2_490m)} more.");
        Toast(typed).ShouldBe(
            $"Saved the package of May {setup.Year}. Net pay becomes {MoneyFormat.Rand(30_751.83m)} from May {setup.Year}, {MoneyFormat.Rand(1_411.83m)} more than before.");
        NetPay(page).ShouldBe([0m, 0m, 29_340m, 29_340m, .. Enumerable.Repeat(30_751.83m, 8)]);
        page.QuerySelectorAll("[data-testid='package-typed']").Length.ShouldBe(2);
        page.QuerySelectorAll("[data-testid='package-typed-remove']").ShouldHaveSingleItem()
            .GetAttribute("hx-post").ShouldBe($"{setup.PayslipUrl}/package/amounts/5/remove");
        Toast(removed).ShouldStartWith($"Removed the package of May {setup.Year}. Net pay becomes {MoneyFormat.Rand(29_340m)}");
        Toast(await setup.PostFormAsync("/package/amounts/0/remove")).ShouldContain("first package can't be removed");
    }

    [Test]
    public async Task ChangingTheFundsStartsFromTheOnesThereAreAndSavesThemInTheNewOrder()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        IHtmlDocument form = await setup.GetAsync("/package/edit?add=true");
        HttpResponseMessage saved = await setup.PostFormAsync(
            "/package", [new("cash", $"{setup.Cash}"), .. Fund("new", "Life cover", "yes", "fixed", "20"), .. Fund($"{setup.Provident}", "", "", "percentage", "6%")]);
        IHtmlDocument page = await setup.PageAsync();

        form.FindByTestId("package-input-amount").ShouldBeNull();
        form.QuerySelectorAll("[data-mnl-rows-list] [data-testid='package-fund-value']").Select(input => input.GetAttribute("value"))
            .ShouldBe(["5", "0.3", MoneyFormat.Editable(10m), ""]);
        Toast(saved).ShouldStartWith("Saved the funds and the cash.");
        page.QuerySelectorAll("[data-testid='package-fund-name']").Select(name => name.TextContent.Trim()).ShouldBe(["Life cover", "Provident fund"]);
        page.ByTestId("package-cash-amount").TextContent.Trim().ShouldBe(MoneyFormat.Rand(46_980m));
    }

    [Test]
    public async Task StoppingKeepsTheAmountsAsTypedOnes()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        IHtmlDocument typed = await setup.PageAsync("?pay=typed");
        HttpResponseMessage stopped = await setup.PostFormAsync("/pay/stop");
        IHtmlDocument page = await setup.PageAsync();

        typed.ByTestId("package-stop").GetAttribute("hx-post").ShouldBe($"{setup.PayslipUrl}/pay/stop");
        Toast(stopped).ShouldBe("The payslip's lines keep what they plan, as typed amounts. The net pay stays the same.");
        page.ByTestId("budget-pay-typed").TextContent.ShouldContain("on the budget page");
        NetPay(page)[2..].ShouldAllBe(net => net == 29_340m);
        await setup.CommitAsync(setup.Cash, 48_000m);
        Toast(await setup.PostFormAsync("/pay/stop")).ShouldBe("The payslip's amounts are already typed.");
        (await setup.TypeAsync("5", "1")).Triggers().ShouldContain("no package");
        (await setup.Client.HtmxAsync(HttpMethod.Get, $"{setup.PayslipUrl}/package/amounts/new")).Triggers().ShouldContain("no package");
    }

    [Test]
    public async Task WhatIsWrongIsSaidAtItsField()
    {
        await using Setup setup = await SetupAsync();
        KeyValuePair<string, string>[] provident = Fund($"{setup.Provident}", "", "", "percentage", "5");

        await ItShouldRefuseAsync("error-package-month", Form("13", "50 000", $"{setup.Cash}"));
        await ItShouldRefuseAsync("error-package-amount", Form("0", "0", $"{setup.Cash}"));
        await ItShouldRefuseAsync("error-package-cash", Form("0", "50 000", ""));
        await ItShouldRefuseAsync("error-package-cash", [.. Form("0", "50 000", "new"), new("cashName", " ")]);
        await ItShouldRefuseAsync("error-package-cash", Form("0", "50 000", $"{Guid.NewGuid()}"));
        await ItShouldRefuseAsync("error-package-funds", [.. Form("0", "50 000", $"{setup.Cash}"), .. provident, .. Fund("nothing", "", "", "fixed", "1")], "Fund 2: Choose a line.");
        await ItShouldRefuseAsync("error-package-funds", [.. Form("0", "50 000", $"{setup.Cash}"), .. Fund("new", "", "", "fixed", "1")], "name");
        await ItShouldRefuseAsync("error-package-funds", [.. Form("0", "50 000", $"{setup.Cash}"), .. Fund("new", "Life", "", "fixed", "1")], "taxed");
        await ItShouldRefuseAsync("error-package-funds", [.. Form("0", "50 000", $"{setup.Cash}"), .. Fund("new", "Life", "no", "fixed", "x")], "rand");
        await ItShouldRefuseAsync("error-package-funds", [.. Form("0", "50 000", $"{setup.Cash}"), .. Fund("new", "Life", "no", "percentage", "101")], "0 to 100");
        await ItShouldRefuseAsync("error-package-funds", [.. Form("0", "50 000", $"{setup.Cash}"), .. provident, .. provident], "chosen twice");
        await ItShouldRefuseAsync("error-package-funds", [.. Form("0", "50 000", $"{setup.Cash}"), .. Fund("new", "Life", "no", "fixed", "50 001")], "more than the package");
        (await setup.PageAsync("?pay=package")).FindByTestId("package-empty").ShouldNotBeNull();

        await setup.SetUpAsync();
        HttpResponseMessage tooLittle = await setup.TypeAsync("4", "5");
        tooLittle.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await tooLittle.DocumentAsync()).ByTestId("error-type-package-amount").TextContent.ShouldContain("more than the package");
        (await (await setup.TypeAsync("13", "")).DocumentAsync()).ByTestId("error-type-package-month").ShouldNotBeNull();

        async Task ItShouldRefuseAsync(string field, KeyValuePair<string, string>[] form, string says = "")
        {
            HttpResponseMessage refused = await setup.PostFormAsync("/package", form);
            refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await refused.DocumentAsync()).ByTestId(field).TextContent.ShouldContain(says);
        }
    }

    [Test]
    public async Task TheLinesTakeNoTypedAmountsAnywhereButAMonthCanBeTypedOver()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();

        HttpResponseMessage commit = await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/commits", new CommitRequest(4, [new LineAmountDto(setup.Cash, 1m)]), Cancellation);
        HttpResponseMessage removed = await setup.Client.DeleteAsync($"/api/budgets/{setup.Year}/lines/{setup.Provident}", Cancellation);
        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{setup.Year}/lines/{setup.Cash}/adjust")).DocumentAsync();
        IHtmlDocument grid = await setup.GridAsync($"&edit={setup.Payslip.NetPay.CategoryId}");
        (await setup.Client.PutAsJsonAsync($"/api/budgets/{setup.Year}/lines/{setup.Provident}/overrides/4", new { amount = 5_000m }, Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage tooMuch = await setup.Client.PutAsJsonAsync(
            $"/api/budgets/{setup.Year}/lines/{setup.Provident}/overrides/5", new { amount = 50_000m }, Cancellation);

        commit.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await commit.Content.ReadAsStringAsync(Cancellation)).ShouldContain("Budget.LineFollowsPackage");
        removed.IsSuccessStatusCode.ShouldBeFalse();
        (await removed.Content.ReadAsStringAsync(Cancellation)).ShouldContain("package works out Provident fund");
        panel.Body!.TextContent.ShouldContain("worked out from the package, on its payslip's page");
        grid.ByTestId("budget-plan-form").TextContent.ShouldContain("Worked out from the payslip's package");
        NetPay(await setup.PageAsync())[3].ShouldBe(29_340m - 2_500m + 1_000m);
        tooMuch.IsSuccessStatusCode.ShouldBeFalse();
        (await tooMuch.Content.ReadAsStringAsync(Cancellation)).ShouldContain("Budget.InvalidPackage");
    }

    [Test]
    public async Task NextYearStartsWithDecembersPackage()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();
        await setup.TypeAsync("5", "52 490.00");

        (await setup.Client.PostAsJsonAsync($"/api/budgets/{setup.Year}/copy", new { }, Cancellation)).EnsureSuccessStatusCode();
        PayslipDto next = (await setup.PayslipAsync(setup.Year + 1)).Payslip;
        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets/{setup.Year + 1}/payslips/{next.Id}/pay", Cancellation)).DocumentAsync();

        page.ByTestId("package-typed-amount").TextContent.Trim().ShouldBe(MoneyFormat.Rand(52_490m));
        page.ByTestId("package-typed-from").TextContent.Trim().ShouldBe($"from December {setup.Year}");
        page.QuerySelectorAll("[data-testid='package-fund']").Length.ShouldBe(3);
        NetPay(page).ShouldAllBe(net => net == 30_751.83m);
    }

    [Test]
    public async Task ReadersSeeThePackageWithoutButtonsAndCannotChangeIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(BudgetOn, MidMarch(setup.Year), role: "Menlo.Reader");
        using HttpClient reader = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await reader.GetAsync($"{setup.PayslipUrl}/pay", Cancellation)).DocumentAsync();

        page.ByTestId("package-cash-amount").TextContent.Trim().ShouldBe(MoneyFormat.Rand(47_340m));
        foreach (string button in new[] { "package-type", "package-add-fund", "package-change" })
        {
            page.FindByTestId(button).ShouldBeNull();
        }

        foreach (string address in new[] { "/package", "/package/amounts", "/package/amounts/5/remove", "/pay/stop" })
        {
            (await reader.HtmxAsync(HttpMethod.Post, $"{setup.PayslipUrl}{address}", [])).StatusCode.ShouldBe(HttpStatusCode.Forbidden, address);
        }
    }

    [Test]
    public async Task AProposalCannotHoldAPackage()
    {
        await using Setup setup = await SetupAsync();
        await setup.SetUpAsync();
        ProposalDto proposal = await setup.PostAsync<ProposalDto>("proposals", new CreateProposalRequest("Raise"));
        (await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/proposals/{proposal.Id}/work")).EnsureSuccessStatusCode();

        IHtmlDocument funds = await (await setup.SetUpAsync()).DocumentAsync();
        IHtmlDocument typed = await (await setup.TypeAsync("5", "52 490.00")).DocumentAsync();
        HttpResponseMessage stopped = await setup.PostFormAsync("/pay/stop");

        funds.ByTestId("package-form-error").TextContent.ShouldContain("Stop working on Raise");
        typed.ByTestId("type-package-form-error").TextContent.ShouldContain("Stop working on Raise");
        Toast(stopped).ShouldContain("Stop working on Raise");
        NetPay(await setup.PageAsync("?pay=package"))[2..].ShouldAllBe(net => net == 29_340m);
    }

    [Test]
    public async Task APayslipThatIsNotThereIsSaidInAToast()
    {
        await using Setup setup = await SetupAsync();
        string gone = $"/budgets/{setup.Year}/payslips/{Guid.NewGuid()}";

        foreach ((HttpMethod method, string address) in new[]
        {
            (HttpMethod.Get, "/package/edit"), (HttpMethod.Post, "/package"), (HttpMethod.Get, "/package/amounts/new"),
            (HttpMethod.Post, "/package/amounts"), (HttpMethod.Post, "/package/amounts/5/remove"), (HttpMethod.Post, "/pay/stop")
        })
        {
            HttpResponseMessage response = await setup.Client.HtmxAsync(method, gone + address, method == HttpMethod.Post ? [] : null);
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, address);
            response.Triggers().ShouldContain("mnl:toast");
        }
    }

    private static KeyValuePair<string, string>[] Form(string month, string package, string cash) =>
        [new("month", month), new("package", package), new("cash", cash)];

    private static KeyValuePair<string, string>[] Fund(string line, string name, string taxed, string share, string value) =>
        [new("fundLine", line), new("fundName", name), new("fundTaxed", taxed), new("fundShare", share), new("fundValue", value)];

    private static List<string> Options(IHtmlDocument form, string testId) =>
        [.. form.QuerySelector($"[data-testid='{testId}']")!.QuerySelectorAll("option").Select(option => option.TextContent.Trim())];

    private static string Selected(IHtmlDocument form, string testId) => ((IHtmlSelectElement)form.ByTestId(testId)).Value!;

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
        setup.Payslip = await setup.PostAsync<PayslipDto>("payslips", new CreatePayslipRequest(member.Id.Value, "Main job", category));
        setup.Cash = await setup.AddLineAsync("Cash", PayslipKind.Earning);
        Guid allowance = await setup.AddLineAsync("Allowance", PayslipKind.Earning);
        setup.Provident = await setup.AddLineAsync("Provident fund", PayslipKind.CompanyContribution, isTaxed: false);
        await setup.AddLineAsync("PAYE", PayslipKind.Tax);
        Guid medical = await setup.AddLineAsync("Medical aid", PayslipKind.DeductionAfterTax);
        await setup.PostAsync<JsonElement>(
            "commits",
            new CommitRequest(
                3,
                [
                    new LineAmountDto(setup.Cash, 40_000m),
                    new LineAmountDto(allowance, 1_000m),
                    new LineAmountDto(setup.Provident, 2_000m),
                    new LineAmountDto(medical, 4_000m)
                ]));
        (await setup.PostFormAsync("/tax", [new("month", "0"), new("tax", "15000"), new("taxableIncome", "48500"), new("topRate", "40")]))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return setup;
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, int year) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public PayslipDto Payslip { get; set; } = null!;

        public Guid Cash { get; set; }

        public Guid Provident { get; set; }

        public string PayslipUrl => $"/budgets/{year}/payslips/{Payslip.Id}";

        public async Task<IHtmlDocument> PageAsync(string query = "")
        {
            HttpResponseMessage response = await client.GetAsync($"{PayslipUrl}/pay{query}", Cancellation);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return await response.DocumentAsync();
        }

        public async Task<IHtmlDocument> GridAsync(string query = "") =>
            await (await client.GetAsync($"/budgets?year={year}&open=all{query}", Cancellation)).DocumentAsync();

        public async Task<IHtmlDocument> GetAsync(string address) =>
            await (await client.HtmxAsync(HttpMethod.Get, PayslipUrl + address)).DocumentAsync();

        public Task<HttpResponseMessage> PostFormAsync(string address, KeyValuePair<string, string>[]? form = null) =>
            client.HtmxAsync(HttpMethod.Post, PayslipUrl + address, form ?? []);

        public Task<HttpResponseMessage> SetUpAsync() => PostFormAsync(
            "/package",
            [
                .. Form("0", "50 000.00", $"{Cash}"),
                .. Fund($"{Provident}", "", "", "percentage", "5"),
                .. Fund("new", "Disability", "yes", "percentage", "0,3"),
                .. Fund("new", "", "", "percentage", ""),
                .. Fund("new", "Funeral", "yes", "fixed", "10")
            ]);

        public Task<HttpResponseMessage> TypeAsync(string month, string package) =>
            PostFormAsync("/package/amounts", [new("month", month), new("package", package)]);

        public Task CommitAsync(Guid line, decimal amount) =>
            PostAsync<JsonElement>("commits", new CommitRequest(4, [new LineAmountDto(line, amount)]));

        public async Task<PayslipLinesDto> PayslipAsync(int? of = null)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<PayslipHandlers>().ListAsync(of ?? year, Cancellation))!.Single();
        }

        public async Task<Guid> AddLineAsync(string name, PayslipKind kind, bool isTaxed = true) => (await PostAsync<LineDto>(
            "lines",
            new AddLineRequest(
                Payslip.NetPay.CategoryId,
                name,
                kind == PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense,
                LineType.Fixed,
                null,
                null,
                PayslipId: Payslip.Id,
                PayslipKind: kind,
                IsTaxed: isTaxed))).Id;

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
