using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The payments row under a line in a real browser: clicking a line's actual opens the month's payments under it
/// without a page load, a payment added from there is listed, and Nothing this month is offered while none is recorded.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetPaymentsBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberAddsAPaymentFromALinesActual()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await WaterAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-line-amount").Nth(2).GetByTestId("budget-actual").ClickAsync();
        await ItShouldOpenTheMonthUnderTheLine();

        await page.GetByTestId("budget-payment-amount").FillAsync("250.00");
        await page.GetByTestId("budget-payment-note").FillAsync("Municipality");
        await page.GetByTestId("budget-payment-save").ClickAsync();
        await app.HtmxIdleAsync();
        await ItShouldListThePaymentAndKeepTheRowOpen();

        await page.GetByTestId("budget-payments-close").ClickAsync();
        await app.HtmxIdleAsync();
        await Expect(page.GetByTestId("budget-payments")).ToHaveCountAsync(0);

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldOpenTheMonthUnderTheLine()
        {
            await Expect(page.GetByTestId("budget-payments-title")).ToHaveTextAsync("Payments in March");
            await Expect(page.GetByTestId("budget-payments-nothing")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-payment-date")).ToHaveValueAsync($"{year}-03-15");
        }

        async Task ItShouldListThePaymentAndKeepTheRowOpen()
        {
            await Expect(page.GetByTestId("budget-payment")).ToHaveCountAsync(1);
            await Expect(page.GetByTestId("budget-payment-note").First).ToContainTextAsync("Municipality");
            await Expect(page.GetByTestId("budget-payments-nothing")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberRecordsNothingThisMonth()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await WaterAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-line-amount").Nth(0).GetByTestId("budget-actual").ClickAsync();
        await page.GetByTestId("budget-payments-nothing").ClickAsync();
        await app.HtmxIdleAsync();

        await Expect(page.GetByTestId("budget-payment")).ToHaveAttributeAsync("data-nothing", "true");
        await Expect(page.GetByTestId("budget-payments-nothing")).ToHaveCountAsync(0);
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberChangesOnePaymentAndRemovesAnotherFromALinesRow()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await WaterAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-line-amount").Nth(2).GetByTestId("budget-actual").ClickAsync();
        ILocator add = page.GetByTestId("budget-payments-add");
        await add.GetByTestId("budget-payment-amount").FillAsync("250.00");
        await add.GetByTestId("budget-payment-note").FillAsync("Municipality");
        await add.GetByTestId("budget-payment-save").ClickAsync();
        await app.HtmxIdleAsync();
        await add.Locator("summary").ClickAsync();
        await add.GetByTestId("budget-payment-amount").FillAsync("100.00");
        await add.GetByTestId("budget-payment-note").FillAsync("Electricity");
        await add.GetByTestId("budget-payment-save").ClickAsync();
        await app.HtmxIdleAsync();
        await Expect(page.GetByTestId("budget-payment")).ToHaveCountAsync(2);

        ILocator municipality = page.GetByTestId("budget-payment").Filter(new() { HasText = "Municipality" });
        await municipality.GetByTestId("budget-payment-change").ClickAsync();
        ILocator editing = page.Locator("[data-testid='budget-payment'][data-editing='true']");
        await Expect(editing.GetByTestId("budget-payment-amount")).ToHaveValueAsync("250.00");
        await editing.GetByTestId("budget-payment-amount").FillAsync("300.00");
        await editing.GetByTestId("budget-payment-save").ClickAsync();
        await app.HtmxIdleAsync();
        await ItShouldShowTheChangedAmount();

        await page.GetByTestId("budget-payment").Filter(new() { HasText = "Electricity" }).GetByTestId("budget-payment-remove").ClickAsync();
        await app.HtmxIdleAsync();
        await ItShouldHaveRemovedOnlyThatPayment();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldShowTheChangedAmount()
        {
            await Expect(page.Locator("[data-editing='true']")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-payment").Filter(new() { HasText = "Municipality" }).GetByTestId("budget-payment-share"))
                .ToContainTextAsync("300.00");
        }

        async Task ItShouldHaveRemovedOnlyThatPayment()
        {
            await Expect(page.GetByTestId("budget-payment")).ToHaveCountAsync(1);
            await Expect(page.GetByTestId("budget-payment")).ToContainTextAsync("Municipality");
        }
    }

    private static async Task WaterAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        Guid payer = (await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"Anna {Guid.NewGuid():N}")).Id.Value;

        (await lines.AddLineAsync(
            year,
            new AddLineRequest(home, "Water", LineDirection.Expense, LineType.Fixed, [new PayerDto(payer, 100)], new BeneficiaryDto(Household: true)),
            cancellation)).IsSuccess.ShouldBeTrue();
    }
}
