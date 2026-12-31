using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// A payslip's page on a phone: its tax worked out from the last known tax, in a real browser. It is March, and the
/// payslip earns R45 000 in cash and R3 500 in allowance from then on.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetPayBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly ViewportSize Phone = new() { Width = 390, Height = 844 };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberAddsAKnownTaxAndTheTaxAndNetPayFollowTheAllowanceOnAPhone(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)), Phone, scheme);
        IPage page = app.Page;
        Guid category = await PayslipAsync(app.Services, year);
        ILocator form = page.GetByTestId("known-tax-form");
        ILocator toast = page.GetByTestId("mnl-toast").Last;

        await page.GotoAsync($"/budgets?year={year}&panel=year&open=all");
        await page.GetByTestId("payslip-tools-name").ClickAsync();
        await Expect(page.GetByTestId("budget-pay-title")).ToHaveTextAsync("Main job");
        string payUrl = page.Url;
        await page.GetByTestId("budget-pay-way").GetByText("Last known tax").ClickAsync();
        await page.GetByTestId("known-tax-add").ClickAsync();
        await ItShouldStartWithWhatMenloPlannedForTheMonthChosen();

        await form.GetByTestId("known-tax-input-tax").FillAsync("15000");
        await form.GetByTestId("known-tax-input-rate").FillAsync("140");
        await form.GetByTestId("known-tax-save").ClickAsync();
        await Expect(form.GetByTestId("error-known-tax-rate")).ToBeVisibleAsync();
        await ItShouldFitThePhone();

        await form.GetByTestId("known-tax-input-rate").FillAsync("40");
        await form.GetByTestId("known-tax-save").ClickAsync();
        await Expect(toast).ToContainTextAsync($"Net pay becomes {MoneyFormat.Rand(33_500m)} from March {year}");
        await ItShouldPlan("April", tax: 15_000m, netPay: 33_500m);

        await page.GotoAsync($"/budgets?year={year}&edit={category}&open=all");
        ILocator plan = page.GetByTestId("budget-plan-form");
        await plan.GetByLabel("Allowance (Income)", new() { Exact = true }).FillAsync("4500");
        await plan.GetByTestId("plan-save").ClickAsync();
        await Expect(toast).ToContainTextAsync("Saved Payslips from March");
        await page.GotoAsync(payUrl);

        await ItShouldPlan("April", tax: 15_400m, netPay: 34_100m);
        await ItShouldFitThePhone();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldStartWithWhatMenloPlannedForTheMonthChosen()
        {
            ILocator taxable = form.GetByTestId("known-tax-input-taxable");
            await Expect(form.GetByTestId("known-tax-input-month")).ToHaveValueAsync("3");
            await Expect(taxable).ToHaveValueAsync(MoneyFormat.Editable(48_500m));
            await form.GetByTestId("known-tax-input-month").SelectOptionAsync("1");
            await Expect(taxable).ToHaveValueAsync(MoneyFormat.Editable(0m));
            await form.GetByTestId("known-tax-input-month").SelectOptionAsync("3");
            await Expect(taxable).ToHaveValueAsync(MoneyFormat.Editable(48_500m));
            await app.HtmxIdleAsync();
        }

        async Task ItShouldPlan(string month, decimal tax, decimal netPay)
        {
            ILocator row = page.GetByTestId("budget-pay-month").Filter(new() { HasText = month });
            await Expect(row.GetByTestId("budget-pay-tax")).ToHaveTextAsync(MoneyFormat.Rand(tax));
            await Expect(row.GetByTestId("budget-pay-net")).ToHaveTextAsync(MoneyFormat.Rand(netPay));
        }

        async Task ItShouldFitThePhone() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberSetsUpAPackageAndTypesARealOneWithTheKeyboardOnAPhone(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)), Phone, scheme);
        IPage page = app.Page;
        await PayslipAsync(app.Services, year);
        Guid payslip = (await PayslipOfAsync(app.Services, year)).Id;

        ILocator form = page.GetByTestId("package-form");
        ILocator typeForm = page.GetByTestId("type-package-form");
        ILocator toast = page.GetByTestId("mnl-toast").Last;

        await page.GotoAsync($"/budgets/{year}/payslips/{payslip}/pay?pay=package");
        await page.GetByTestId("package-set-up").PressAsync("Enter");
        await form.GetByTestId("package-input-amount").FocusAsync();
        await page.Keyboard.TypeAsync("50000");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Tab");
        await Expect(form.GetByTestId("package-input-cash")).ToBeFocusedAsync();
        await page.Keyboard.TypeAsync("Cash");
        await Expect(form.GetByTestId("package-input-cash-name")).ToBeHiddenAsync();
        await TypeFundAsync("Provident fund", "Not", "5");
        await form.GetByTestId("package-fund-add").PressAsync("Enter");
        await Expect(form.GetByTestId("package-fund-line").Last).ToBeFocusedAsync();
        await TypeFundAsync("Disability", "Taxed", "0.3");
        await ItShouldFitThePhone();
        await page.Keyboard.PressAsync("Enter");
        await Expect(toast).ToContainTextAsync($"Net pay becomes {MoneyFormat.Rand(50_850m)} from March {year}");
        await Expect(page.GetByTestId("package-cash-amount")).ToHaveTextAsync(MoneyFormat.Rand(47_350m));
        await Expect(page.GetByTestId("package-fund-share").First).ToHaveTextAsync("5%, not taxed");

        await page.GetByTestId("package-type").PressAsync("Enter");
        await typeForm.GetByTestId("type-package-input-month").FocusAsync();
        await page.Keyboard.TypeAsync("May");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.TypeAsync("52490");
        await Expect(typeForm.GetByTestId("type-package-compare")).ToHaveTextAsync(
            $"Menlo has {MoneyFormat.Rand(50_000m)} for May {year}. Yours is {MoneyFormat.Rand(2_490m)} more.");
        await ItShouldFitThePhone();
        await app.HtmxIdleAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(toast).ToContainTextAsync($"Saved the package of May {year}. Net pay becomes {MoneyFormat.Rand(53_208.03m)}");
        await Expect(page.GetByTestId("package-typed")).ToHaveCountAsync(2);
        await ItShouldFitThePhone();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task TypeFundAsync(string name, string taxed, string percentage)
        {
            await form.GetByTestId("package-fund-name-input").Last.FocusAsync();
            await page.Keyboard.TypeAsync(name);
            await page.Keyboard.PressAsync("Tab");
            await page.Keyboard.TypeAsync(taxed);
            await page.Keyboard.PressAsync("Tab");
            await page.Keyboard.PressAsync("Tab");
            await Expect(form.GetByTestId("package-fund-value").Last).ToBeFocusedAsync();
            await page.Keyboard.TypeAsync(percentage);
        }

        async Task ItShouldFitThePhone() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task AMemberFillsInTheHoursChangesAMonthAndSeesTheNetPayInTheGridOnAPhone(ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)), Phone, scheme);
        IPage page = app.Page;
        await PayslipAsync(app.Services, year);
        PayslipDto payslip = await PayslipOfAsync(app.Services, year);
        ILocator form = page.GetByTestId("hourly-form");
        ILocator toast = page.GetByTestId("mnl-toast").Last;

        await page.GotoAsync($"/budgets/{year}/payslips/{payslip.Id}/pay");
        await page.GetByTestId("budget-pay-source").GetByText("Hourly rate").ClickAsync();
        await page.GetByTestId("hourly-set-up").ClickAsync();
        await form.GetByTestId("hourly-input-rate").FillAsync("400");
        await form.GetByTestId("hourly-input-hours").FillAsync("70");
        await form.GetByTestId("hourly-input-line").SelectOptionAsync("Cash");
        await Expect(form.GetByTestId("hourly-input-line-name")).ToBeHiddenAsync();
        await ItShouldFitThePhone();
        await form.GetByTestId("hourly-save").ClickAsync();
        await Expect(toast).ToContainTextAsync($"Net pay becomes {MoneyFormat.Rand(31_500m)} from March {year}");

        await page.GetByTestId("hours-every").FillAsync("80");
        await page.GetByTestId("hours-every").PressAsync("Enter");
        await Expect(page.GetByTestId("hours-12")).ToHaveValueAsync("80");
        await Expect(page.GetByTestId("hours-1")).ToHaveTextAsync("70");
        await page.GetByTestId("hours-4").FillAsync("64");
        await ItShouldFitThePhone();
        await page.GetByTestId("hours-save").ClickAsync();
        await Expect(toast).ToContainTextAsync($"Saved the hours. Net pay for {year} becomes {MoneyFormat.Rand(348_600m)}");
        await Expect(page.GetByTestId("budget-pay-net").Nth(3)).ToHaveTextAsync(MoneyFormat.Rand(29_100m));
        await app.HtmxIdleAsync();
        await ItShouldFitThePhone();

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator amounts = page.GetByTestId("budget-payslip-amount");
        await Expect(amounts.Nth(2)).ToContainTextAsync("35 500");
        await Expect(amounts.Nth(3)).ToContainTextAsync("29 100");
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldFitThePhone() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    public async Task ACompanyContributionsFormAsksWhetherItIsTaxed()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)), Phone);
        IPage page = app.Page;
        Guid category = await PayslipAsync(app.Services, year);
        ILocator panel = page.GetByTestId("budget-line-panel");

        await page.GotoAsync($"/budgets?year={year}&edit={category}&open=all");
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-add-line").ClickAsync();
        await panel.GetByTestId("line-name").FillAsync("Company medical");
        await panel.GetByTestId("line-payslip").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await panel.GetByTestId("line-payslip-kind").SelectOptionAsync("Tax");
        await Expect(panel.GetByLabel("Taxed")).ToBeHiddenAsync();
        await panel.GetByTestId("line-payslip-kind").SelectOptionAsync("CompanyContribution");
        await Expect(panel.GetByLabel("Taxed")).ToBeCheckedAsync();
        await panel.GetByLabel("Taxed").UncheckAsync();
        await panel.GetByTestId("line-save").ClickAsync();
        await Expect(panel).ToBeHiddenAsync();

        (await LinesAsync(app.Services, year)).Single(line => line.Name == "Company medical").IsTaxed.ShouldBeFalse();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    private static async Task<PayslipDto> PayslipOfAsync(IServiceProvider services, int year)
    {
        using IServiceScope scope = services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<PayslipHandlers>().ListAsync(year, Cancellation))!.Single().Payslip;
    }

    private static async Task<IReadOnlyList<LineDto>> LinesAsync(IServiceProvider services, int year)
    {
        using IServiceScope scope = services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<PayslipHandlers>().ListAsync(year, Cancellation))!.Single().Lines;
    }

    // A year with the payslip "Main job", with its cash, allowance and tax lines; returns the category they sit in
    private static async Task<Guid> PayslipAsync(IServiceProvider services, int year)
    {
        User anna = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Anna");

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();

        (await budgets.CreateAsync(year, Cancellation)).IsSuccess.ShouldBeTrue();
        Guid category = (await budgets.AddCategoryAsync(year, "Payslips", null, Cancellation)).Value.Id;
        PayslipDto payslip = (await scope.ServiceProvider.GetRequiredService<PayslipHandlers>()
            .AddAsync(year, new CreatePayslipRequest(anna.Id.Value, "Main job", category), Cancellation)).Value;
        Guid cash = await AddAsync("Cash", LineDirection.Income, PayslipKind.Earning);
        Guid allowance = await AddAsync("Allowance", LineDirection.Income, PayslipKind.Earning);
        await AddAsync("PAYE", LineDirection.Expense, PayslipKind.Tax);
        (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>().CommitAsync(
            year,
            new CommitRequest(3, [new LineAmountDto(cash, 45_000m), new LineAmountDto(allowance, 3_500m)]),
            Cancellation)).IsSuccess.ShouldBeTrue();

        return category;

        async Task<Guid> AddAsync(string name, LineDirection direction, PayslipKind kind) => (await lines.AddLineAsync(
            year,
            new AddLineRequest(category, name, direction, LineType.Fixed, null, null, PayslipId: payslip.Id, PayslipKind: kind),
            Cancellation)).Value.Id;
    }
}
