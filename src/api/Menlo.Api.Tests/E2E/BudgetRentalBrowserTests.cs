using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Rental units on the budget page in a real browser: added and renamed in the Year tools, given a share of an expense
/// line from a month, and chosen as the unit an income line recovers utilities for.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetRentalBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberAddsAUnitSharesARatesLineWithItAndRecoversUtilitiesFromIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        Guid home = await HomeWithRatesAsync(app.Services, year);
        string unit = $"Garden flat {Guid.NewGuid():N}"[..20];
        string renamed = $"Cottage {Guid.NewGuid():N}"[..20];

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-rail-year").ClickAsync();
        await page.GetByTestId("budget-rental-unit-name-input").FillAsync(unit);
        await page.GetByTestId("budget-rental-unit-add").ClickAsync();
        await Expect(page.GetByText($"Added {unit}.")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("budget-rental-unit-name").Filter(new() { HasText = unit })).ToBeVisibleAsync();

        ILocator row = page.GetByTestId("budget-rental-unit").Filter(new() { HasText = unit });
        await row.GetByTestId("budget-rental-unit-edit").ClickAsync();
        await page.GetByTestId("budget-rental-unit-edit-name").FillAsync(string.Empty);
        await page.GetByTestId("budget-rental-unit-edit-save").ClickAsync();
        await Expect(page.GetByTestId("budget-rental-unit-edit-name")).ToHaveAttributeAsync("aria-invalid", "true");
        await page.GetByTestId("budget-rental-unit-edit-name").FillAsync(renamed);
        await page.GetByTestId("budget-rental-unit-edit-save").ClickAsync();
        await Expect(page.GetByTestId("budget-rental-unit-name").Filter(new() { HasText = renamed })).ToBeVisibleAsync();

        ILocator panel = page.GetByTestId("budget-adjust-panel");
        await page.GotoAsync($"/budgets?year={year}&edit={home}&open=all");
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await panel.GetByTestId("adjust-action-rental-share").ClickAsync();
        await panel.GetByTestId("adjust-rental-month").SelectOptionAsync("5");
        await panel.GetByTestId("adjust-rental-unit").SelectOptionAsync(new SelectOptionValue { Label = renamed });
        await panel.GetByTestId("adjust-rental-percent").FillAsync("30");
        await panel.GetByTestId("adjust-save").ClickAsync();
        await Expect(page.GetByText($"Saved the rental share of Rates from May {year}.")).ToBeVisibleAsync();
        await Expect(panel).ToHaveCountAsync(0);

        ILocator linePanel = page.GetByTestId("budget-line-panel");
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-add-line").ClickAsync();
        await linePanel.GetByTestId("line-name").FillAsync("Tenant utilities");
        await linePanel.GetByTestId("line-direction").SelectOptionAsync("income");
        await linePanel.GetByTestId("line-rental-unit").SelectOptionAsync(new SelectOptionValue { Label = renamed });
        await linePanel.GetByTestId("line-payer").SelectOptionAsync(new SelectOptionValue { Label = "Rental Browser Member" });
        await linePanel.GetByTestId("line-save").ClickAsync();
        await Expect(page.GetByText("Added Tenant utilities.")).ToBeVisibleAsync();

        using IServiceScope scope = app.Services.CreateScope();
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        Guid unitId = (await scope.ServiceProvider.GetRequiredService<RentalUnitHandlers>().ListAsync(cancellation)).Single(u => u.Name == renamed).Id;
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        Guid rates = (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>().GetAsync(year, cancellation))!
            .Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
        Guid tenant = (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>().GetAsync(year, cancellation))!
            .Categories.Single().Lines.Single(l => l.Name == "Tenant utilities").Id;
        LineRentalShareDto share = (await lines.GetLineAsync(year, rates, cancellation))!.RentalShares!.Single();
        (share.RentalUnitId, share.FromMonth, share.Percent).ShouldBe((unitId, 5, 30m));
        (await lines.GetLineAsync(year, tenant, cancellation))!.RentalUnitId.ShouldBe(unitId);

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberPicksARentalUnitAndTheGridShowsItsRentalProfit()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string unit = await RentedHomeAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount").Nth(2);
        ILocator choice = page.GetByTestId("budget-view-choice").Filter(new() { HasText = unit });
        await ItShouldListTheUnitWithItsRentalProfit();

        await page.GetByTestId("budget-view-button").ClickAsync();
        await choice.ClickAsync();
        await ItShouldShowTheUnitsView();

        await page.GetByTestId("budget-view-button").ClickAsync();
        await page.GetByTestId("budget-view-choice").Filter(new() { HasText = "Whole plan" }).ClickAsync();
        await ItShouldShowTheWholePlanAgain();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        // Rates is R4 000 from March and the unit has 30% of it, so the unit's profit is R1 600 less R1 200, R400 a month
        async Task ItShouldListTheUnitWithItsRentalProfit() =>
            await Expect(choice.GetByTestId("budget-view-net")).ToContainTextAsync(MoneyFormat.Rand(10 * 400m));

        async Task ItShouldShowTheUnitsView()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&view=rental:[0-9a-f-]{{36}}$");
            await Expect(choice).ToHaveAttributeAsync("aria-current", "true");
            await Expect(rates).ToContainTextAsync(MoneyFormat.Rand(1_200m));
            await Expect(page.GetByTestId("budget-month").Nth(2).GetByTestId("budget-net")).ToContainTextAsync(MoneyFormat.Rand(400m));
        }

        async Task ItShouldShowTheWholePlanAgain() =>
            await Expect(rates).ToContainTextAsync(MoneyFormat.Rand(4_000m));
    }

    [Test]
    public async Task AMemberStagesABiggerShareAndSeesTheUnitsProfitMoveWhileThePlanStays()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string unit = await RentedHomeAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("Bigger share"), TestContext.Current!.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on Bigger share");
        await page.GetByTestId("budget-rail-close").ClickAsync();
        await Expect(page.GetByTestId("budget-rail-panel")).ToHaveCountAsync(0);
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await ItShouldStageTheShare();

        await page.GetByTestId("budget-view-button").ClickAsync();
        await page.GetByTestId("budget-view-choice").Filter(new() { HasText = unit }).ClickAsync();
        ILocator net = page.GetByTestId("budget-month").Nth(4).GetByTestId("budget-net");
        await ItShouldMoveTheUnitsProfit();

        await page.GetByTestId("budget-work-stop").ClickAsync();
        await ItShouldShowThePlansProfitAgain();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldStageTheShare()
        {
            ILocator panel = page.GetByTestId("budget-adjust-panel");
            await panel.GetByTestId("adjust-action-rental-share").ClickAsync();
            await panel.GetByTestId("adjust-rental-month").SelectOptionAsync("5");
            await panel.GetByTestId("adjust-rental-unit").SelectOptionAsync(new SelectOptionValue { Label = unit });
            await panel.GetByTestId("adjust-rental-percent").FillAsync("35");
            await panel.GetByTestId("adjust-save").ClickAsync();
            await Expect(page.GetByText($"Staged the rental share of Rates from May {year} into Bigger share.")).ToBeVisibleAsync();
            await Expect(panel).ToHaveCountAsync(0);
        }

        // R1 600 less 35% of R4 000 is R200, where the plan has R400
        async Task ItShouldMoveTheUnitsProfit()
        {
            await Expect(net).ToContainTextAsync(MoneyFormat.Rand(200m));
            await Expect(net).ToContainTextAsync(MoneyFormat.Rand(400m));
        }

        async Task ItShouldShowThePlansProfitAgain()
        {
            await Expect(page.GetByTestId("budget-work-banner")).ToHaveCountAsync(0);
            await Expect(net).Not.ToContainTextAsync(MoneyFormat.Rand(200m));
            await Expect(net).ToContainTextAsync(MoneyFormat.Rand(400m));
        }
    }

    [Test]
    public async Task AMemberSwitchesToTheTaxYearAndBackToTheGrid()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string unit = await RentedHomeAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-view-button").ClickAsync();
        await page.GetByTestId("budget-view-choice").Filter(new() { HasText = unit }).ClickAsync();
        await Expect(page.GetByTestId("budget-tax-year-switch")).ToHaveTextAsync("Tax year");

        await page.GetByTestId("budget-tax-year-switch").ClickAsync();
        await ItShouldShowTheTaxYearInPlaceOfTheGrid();

        await page.GetByTestId("budget-tax-year-switch").ClickAsync();
        await ItShouldShowTheGridAgain();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        // March is the current month, so it is plan like the months to come; the unit's profit is R400 a month to December
        async Task ItShouldShowTheTaxYearInPlaceOfTheGrid()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&view=rental:[0-9a-f-]{{36}}&taxyear=1$");
            await Expect(page.GetByTestId("budget-tax-year-month")).ToHaveCountAsync(12);
            await Expect(page.GetByTestId("budget-tax-year-month").First.GetByTestId("budget-tax-year-amount")).ToHaveTextAsync(MoneyFormat.Rand(400m));
            await Expect(page.GetByTestId("budget-tax-year-month").First.GetByTestId("budget-tax-year-label")).ToHaveTextAsync("Planned");
            await Expect(page.GetByTestId("budget-tax-year-month").Nth(9).GetByTestId("budget-tax-year-amount")).ToHaveTextAsync(MoneyFormat.Rand(400m));
            await Expect(page.GetByTestId("budget-tax-year-total")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-line-row")).ToHaveCountAsync(0);
        }

        async Task ItShouldShowTheGridAgain()
        {
            await Expect(page.GetByTestId("budget-tax-year-month")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-line-row").First).ToBeVisibleAsync();
        }
    }

    [Test]
    public async Task AMemberStagesAShareOnceSomethingHappensAndTheUnitsViewPreviewsIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string unit = await RentedHomeAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("Second tenant"), TestContext.Current!.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        ILocator panel = page.GetByTestId("budget-adjust-panel");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on Second tenant");
        await page.GetByTestId("budget-rail-close").ClickAsync();
        await Expect(page.GetByTestId("budget-rail-panel")).ToHaveCountAsync(0);
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await panel.GetByTestId("adjust-action-triggered-rental-share").ClickAsync();
        await panel.GetByTestId("adjust-triggered-rental-new-name").FillAsync("Cottage let");
        await panel.GetByTestId("adjust-triggered-rental-new-month").SelectOptionAsync("9");
        await panel.GetByTestId("adjust-triggered-rental-unit").SelectOptionAsync(new SelectOptionValue { Label = unit });
        await panel.GetByTestId("adjust-triggered-rental-percent").FillAsync("50");
        await panel.GetByTestId("adjust-save").ClickAsync();
        await Expect(page.GetByText("Staged the rental share of Rates once Cottage let happens into Second tenant.")).ToBeVisibleAsync();
        await app.HtmxIdleAsync();

        // Rates is R4 000: the unit has 30% of it until September, then half
        await page.GetByTestId("budget-view-button").ClickAsync();
        await page.GetByTestId("budget-view-choice").Filter(new() { HasText = unit }).ClickAsync();
        await Expect(rates.Nth(7)).ToContainTextAsync(MoneyFormat.Rand(1_200m));
        await Expect(rates.Nth(8)).ToContainTextAsync(MoneyFormat.Rand(2_000m));
        await app.HtmxIdleAsync();

        await page.GetByTestId("budget-work-stop").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToHaveCountAsync(0);
        await Expect(rates.Nth(8)).ToContainTextAsync(MoneyFormat.Rand(1_200m));
        await Expect(rates.Nth(8)).Not.ToContainTextAsync(MoneyFormat.Rand(2_000m));

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // A year with Rates at R4 000 a month from March, 30% of it shared with a rental unit that recovers R1 600 a month; returns the unit's name
    private static async Task<string> RentedHomeAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Rental Browser Member");
        string name = $"Garden flat {Guid.NewGuid():N}"[..20];

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
        RentalUnitDto unit = (await scope.ServiceProvider.GetRequiredService<RentalUnitHandlers>().CreateAsync(name, cancellation)).Value;

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        Guid rates = (await lines.AddLineAsync(
            year,
            new AddLineRequest(home, "Rates", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            cancellation)).Value.Id;
        Guid recovery = (await lines.AddLineAsync(
            year,
            new AddLineRequest(home, "Tenant utilities", LineDirection.Income, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true), RentalUnitId: unit.Id),
            cancellation)).Value.Id;
        (await plan.CommitAsync(year, new CommitRequest(3, [new LineAmountDto(rates, 4_000m), new LineAmountDto(recovery, 1_600m)]), cancellation)).IsSuccess.ShouldBeTrue();
        (await plan.SetRentalShareAsync(year, rates, new RentalShareRequest(unit.Id, 30m, 3), cancellation)).IsSuccess.ShouldBeTrue();

        return name;
    }

    // A year with Home, holding Rates paid by a member; returns Home's ID
    private static async Task<Guid> HomeWithRatesAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Rental Browser Member");

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        (await lines.AddLineAsync(
            year,
            new AddLineRequest(home, "Rates", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            cancellation)).IsSuccess.ShouldBeTrue();

        return home;
    }
}
