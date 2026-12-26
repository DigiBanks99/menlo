using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// A member's payslip in their personal view, and a line put in the payslip with its kind from the line panel, in a
/// real browser.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetPayslipBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberSeesTheirPayslipAndPutsALineInIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        (string anna, Guid category) = await PayslipAsync(app.Services, year);
        ILocator payslip = page.GetByTestId("budget-grid");
        ILocator panel = page.GetByTestId("budget-line-panel");

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await ItShouldShowThePayslipAsARowOfTheGridAndNoTableAboveIt();

        await page.GetByTestId("budget-view-button").ClickAsync();
        await page.GetByTestId("budget-view-choice").Filter(new() { HasText = anna }).ClickAsync();
        await ItShouldShowThePayslipWithItsNetPay();

        await page.GotoAsync($"/budgets?year={year}&edit={category}&open=all");
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-add-line").ClickAsync();
        await panel.GetByTestId("line-name").FillAsync("Bonus");
        await panel.GetByTestId("line-direction").SelectOptionAsync("income");
        await panel.GetByTestId("line-payer").SelectOptionAsync(new SelectOptionValue { Label = anna });
        await panel.GetByTestId("line-payslip").SelectOptionAsync(new SelectOptionValue { Label = $"Main job ({anna})" });
        await panel.GetByTestId("line-save").ClickAsync();
        await ItShouldAskForTheKind();

        await panel.GetByTestId("line-payslip-kind").SelectOptionAsync("Earning");
        await panel.GetByTestId("line-save").ClickAsync();
        await Expect(panel).ToBeHiddenAsync();

        await page.GotoAsync($"/budgets?year={year}&view={await ViewOfAsync(page, anna)}&open=all");
        await ItShouldShowTheBonusAmongTheEarnings();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowThePayslipAsARowOfTheGridAndNoTableAboveIt()
        {
            await Expect(page.GetByTestId("budget-payslips")).ToHaveCountAsync(0);
            await Expect(page.Locator("table")).ToHaveCountAsync(1);
            await Expect(payslip.GetByTestId("budget-payslip-name")).ToHaveTextAsync("Main job");
        }

        async Task ItShouldShowThePayslipWithItsNetPay()
        {
            await Expect(payslip.GetByTestId("budget-payslip-name")).ToHaveTextAsync("Main job");
            await Expect(payslip.Locator("tr[data-kind='net']")
                .GetByTestId("budget-payslip-total")).ToContainTextAsync(MoneyFormat.Rand(200_000m));
        }

        async Task ItShouldAskForTheKind() =>
            await Expect(panel.GetByTestId("error-line-payslip-kind")).ToHaveTextAsync("Choose what the line is on the payslip.");

        async Task ItShouldShowTheBonusAmongTheEarnings() =>
            await Expect(payslip.GetByTestId("budget-payslip-label").Filter(new() { HasText = "Bonus" })).ToBeVisibleAsync();

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task ACategoryHoldingARatedTaxLineSavesAndTheGridShowsTheNewTax()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        Guid category = await RatedPayslipAsync(app.Services, year);
        ILocator form = page.GetByTestId("budget-plan-form");

        await page.GotoAsync($"/budgets?year={year}&edit={category}&open=all");
        await ItShouldShowTheTaxLineReadOnlyWithWhatItFollows();

        await form.GetByLabel("Salary (Income)", new() { Exact = true }).FillAsync("30000");
        await form.GetByTestId("plan-save").ClickAsync();
        await ItShouldSayItWasSaved();
        await ItShouldShowTheNewTaxInTheGrid();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowTheTaxLineReadOnlyWithWhatItFollows()
        {
            ILocator tax = form.GetByTestId("plan-line").Filter(new() { HasText = "PAYE" });
            await Expect(tax.GetByTestId("plan-line-follows")).ToHaveTextAsync("25% of Main job gross");
            await Expect(tax.Locator("input")).ToHaveCountAsync(0);
        }

        async Task ItShouldSayItWasSaved() =>
            await Expect(page.GetByTestId("mnl-toast").Last).ToContainTextAsync("Saved Payslips from March");

        async Task ItShouldShowTheNewTaxInTheGrid() =>
            await Expect(page.GetByTestId("budget-grid")).ToContainTextAsync(MoneyFormat.Rand(7_500m));

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberAddsAPayslipPutsALineOnItAndRenamesIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string yearTools = $"/budgets?year={year}&panel=year&open=all";
        ILocator tools = page.GetByTestId("payslip-tools");
        ILocator panel = page.GetByTestId("budget-line-panel");
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetHandlers>()
                .CreateAsync(year, TestContext.Current!.Execution.CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync(yearTools);
        await tools.GetByTestId("payslip-tools-name-input").FillAsync("Main job");
        await tools.GetByTestId("payslip-tools-add").ClickAsync();
        await Expect(tools.GetByTestId("payslip-tools-name")).ToHaveTextAsync("Main job");

        Guid category = await PayslipCategoryAsync(app.Services, year);
        await page.GotoAsync($"/budgets?year={year}&edit={category}&open=all");
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-add-line").ClickAsync();
        await panel.GetByTestId("line-name").FillAsync("Salary");
        await panel.GetByTestId("line-direction").SelectOptionAsync("income");
        await panel.GetByTestId("line-payslip").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await panel.GetByTestId("line-payslip-kind").SelectOptionAsync("Earning");
        await panel.GetByTestId("line-save").ClickAsync();
        await Expect(panel).ToBeHiddenAsync();
        await page.GetByTestId("budget-plan-form").GetByLabel("Salary (Income)", new() { Exact = true }).FillAsync("30000");
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-save").ClickAsync();
        await ItShouldShowTheNetPay();

        await page.GotoAsync(yearTools);
        await tools.GetByTestId("payslip-tools-edit").ClickAsync();
        await tools.GetByTestId("payslip-tools-edit-name").FillAsync("New job");
        await tools.GetByTestId("payslip-tools-edit-save").ClickAsync();
        await Expect(tools.GetByTestId("payslip-tools-name")).ToHaveTextAsync("New job");

        await tools.GetByTestId("payslip-tools-remove").ClickAsync();
        await ItShouldRefuseToRemoveIt();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldShowTheNetPay() =>
            await Expect(page.GetByTestId("budget-grid").Locator("tr[data-kind='net']").GetByTestId("budget-payslip-total"))
                .ToContainTextAsync(MoneyFormat.Rand(300_000m));

        async Task ItShouldRefuseToRemoveIt()
        {
            await Expect(page.GetByTestId("mnl-toast").Last).ToContainTextAsync("A payslip with lines other than its net pay can't be removed.");
            await Expect(tools.GetByTestId("payslip-tools-name")).ToHaveTextAsync("New job");
        }
    }

    // The category the year's only payslip has its net pay in
    private static async Task<Guid> PayslipCategoryAsync(IServiceProvider services, int year)
    {
        using IServiceScope scope = services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<PayslipHandlers>()
            .ListAsync(year, TestContext.Current!.Execution.CancellationToken))!.Single().Payslip.NetPay.CategoryId;
    }

    // The id of a member's view, read from their choice in the picker
    private static async Task<string> ViewOfAsync(IPage page, string member)
    {
        await page.GotoAsync(page.Url);
        string? href = await page.GetByTestId("budget-view-choice").Filter(new() { HasText = member }).GetAttributeAsync("href");
        return href!.Split("view=")[1].Split('&')[0];
    }

    // A year with Anna's payslip "Main job": salary R20 000 a month from March, no other lines; returns her name and the
    // category the payslip's lines sit in
    private static async Task<(string Name, Guid Category)> PayslipAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string name = $"Anna {Guid.NewGuid():N}";
        User anna = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: name);

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
        PayslipHandlers payslips = scope.ServiceProvider.GetRequiredService<PayslipHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid category = (await budgets.AddCategoryAsync(year, "Payslips", null, cancellation)).Value.Id;
        PayslipDto payslip = (await payslips.AddAsync(year, new CreatePayslipRequest(anna.Id.Value, "Main job", category), cancellation)).Value;
        Guid salary = (await lines.AddLineAsync(
            year,
            new AddLineRequest(category, "Salary", LineDirection.Income, LineType.Fixed, null, null, PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning),
            cancellation)).Value.Id;
        (await plan.CommitAsync(year, new CommitRequest(3, [new LineAmountDto(salary, 20_000m)]), cancellation)).IsSuccess.ShouldBeTrue();

        return (name, category);
    }

    // A year with a payslip "Main job" holding salary R20 000 a month from March and a PAYE line at 25% of its gross;
    // returns the category the payslip's lines sit in
    private static async Task<Guid> RatedPayslipAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        (string _, Guid category) = await PayslipAsync(services, year);

        using IServiceScope scope = services.CreateScope();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
        PayslipHandlers payslips = scope.ServiceProvider.GetRequiredService<PayslipHandlers>();

        Guid payslip = (await payslips.ListAsync(year, cancellation))!.Single().Payslip.Id;
        Guid tax = (await lines.AddLineAsync(
            year,
            new AddLineRequest(category, "PAYE", LineDirection.Expense, LineType.Fixed, null, null, PayslipId: payslip, PayslipKind: PayslipKind.Tax),
            cancellation)).Value.Id;
        (await plan.CommitAsync(year, new CommitRequest(3, [new LineAmountDto(tax, 1m)]), cancellation)).IsSuccess.ShouldBeTrue();
        (await lines.EditLineAsync(year, tax, new EditLineRequest(Percentage: new PercentageValue(25m, BasePayslipId: payslip)), cancellation)).IsSuccess.ShouldBeTrue();

        return category;
    }
}
