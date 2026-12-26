using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// A line set as a percentage of another line from its Adjust panel, in a real browser, with the current month pinned
/// to March.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetPercentageBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    // A cell holds its planned amount, then its actual under it
    private static Regex Planned(string amount) =>
        new($"^{Regex.Escape("R " + amount)}(?:\\s*(?:Actual|Stand-in).*)?$", RegexOptions.Singleline);

    [Test]
    public async Task AMemberSetsALineToAPercentageOfAnotherSeesThePreviewAndTheGridsPLetterThenClearsIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator giving = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Giving" }).GetByTestId("budget-line-amount");
        ILocator panel = page.GetByTestId("budget-adjust-panel");

        await OpenGivingAdjust();
        await panel.GetByTestId("adjust-action-percentage").ClickAsync();
        IElementHandle save = (await panel.GetByTestId("adjust-save").ElementHandleAsync())!;
        await ItShouldShowThePreviewAsTheMemberTypesAndChooses();
        (await save.EvaluateAsync<bool>("button => button.isConnected")).ShouldBeTrue("a refresh must not swap out the Save button, or a click on it can be lost");

        await app.HtmxIdleAsync();
        await panel.GetByTestId("adjust-save").ClickAsync();
        await ItShouldPlanTenPercentOfWagesWithAPInEachWorkedOutMonth();

        await OpenGivingAdjust();
        await ItShouldOfferOnlyItsPercentageOneMonthAndWhoPays();

        await panel.GetByTestId("adjust-action-percentage").ClickAsync();
        await panel.GetByTestId("adjust-percentage-clear").ClickAsync();
        await ItShouldKeepTheAmountsAsTypedAndDropTheP();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task OpenGivingAdjust()
        {
            if (await page.GetByTestId("budget-plan-form").CountAsync() == 0)
            {
                await page.GetByTestId("budget-category-edit").First.ClickAsync();
            }

            await page.GetByTestId("budget-plan-form").GetByTestId("plan-line").Filter(new() { HasText = "Giving" }).GetByTestId("plan-line-adjust").ClickAsync();
            await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Giving");
        }

        async Task ItShouldShowThePreviewAsTheMemberTypesAndChooses()
        {
            await panel.GetByTestId("adjust-percentage-rate").FillAsync("10");
            await panel.GetByTestId("adjust-percentage-base").SelectOptionAsync(new SelectOptionValue { Label = "Home > Wages" });
            await Expect(panel.GetByTestId("adjust-percentage-preview"))
                .ToHaveTextAsync("From March it plans R 2 000.00 (10% of Wages), and follows it each month.");
            await Expect(panel.GetByTestId("adjust-percentage-rate")).ToHaveValueAsync("10");
            await Expect(panel.GetByTestId("adjust-percentage-base")).ToHaveValueAsync(new Regex("^line:"));
        }

        async Task ItShouldPlanTenPercentOfWagesWithAPInEachWorkedOutMonth()
        {
            await Expect(page.GetByText("Giving is now 10% of Wages.")).ToBeVisibleAsync();
            await Expect(giving.Nth(1)).ToHaveTextAsync(Planned("0.00")); // February is frozen
            await Expect(giving.Nth(1).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
            await Expect(giving.Nth(2)).ToContainTextAsync("2 000.00");
            await Expect(giving.Nth(2).GetByTestId("budget-line-layers")).ToHaveTextAsync("P");
            await Expect(giving.Nth(11).GetByTestId("budget-line-layers")).ToHaveTextAsync("P");
            await Expect(giving.Nth(2).GetByTestId("budget-line-layers")).ToHaveAttributeAsync("title", "Percentage: 10% of Wages");
            await Expect(page.GetByTestId("budget-plan-form").GetByTestId("plan-line").Filter(new() { HasText = "Giving" }).GetByTestId("plan-line-follows"))
                .ToHaveTextAsync("10% of Wages");
        }

        async Task ItShouldOfferOnlyItsPercentageOneMonthAndWhoPays()
        {
            await Expect(panel.GetByTestId("adjust-action-percentage")).ToHaveTextAsync("Its percentage");
            await Expect(panel.GetByTestId("adjust-action-one-month")).ToBeVisibleAsync();
            await Expect(panel.GetByTestId("adjust-action-payers")).ToBeVisibleAsync();
            await Expect(panel.GetByTestId("adjust-action-from-month")).ToHaveCountAsync(0);
            await Expect(panel.GetByTestId("adjust-action-yearly")).ToHaveCountAsync(0);
        }

        async Task ItShouldKeepTheAmountsAsTypedAndDropTheP()
        {
            await Expect(page.GetByText("no longer follows another line")).ToBeVisibleAsync();
            await Expect(giving.Nth(2)).ToContainTextAsync("2 000.00");
            await Expect(page.GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberWorkingOnAProposalStagesAPercentageAndSeesTheLineAndItsFollowerMoveBeforeCommitting()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeAsync(app.Services, year);
        await GivingHalvedIntoCharityAsync(app.Services, year);
        ILocator giving = page.GetByTestId("budget-line-row").Filter(new() { Has = page.GetByTestId("budget-line-name").GetByText("Giving", new() { Exact = true }) }).GetByTestId("budget-line-amount");
        ILocator charity = page.GetByTestId("budget-line-row").Filter(new() { Has = page.GetByTestId("budget-line-name").GetByText("Charity", new() { Exact = true }) }).GetByTestId("budget-line-amount");
        ILocator panel = page.GetByTestId("budget-adjust-panel");

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on Tithe first");
        await page.GetByTestId("budget-rail-close").ClickAsync();
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByRole(AriaRole.Button, new() { Name = "Adjust Giving" }).ClickAsync();
        await panel.GetByTestId("adjust-action-percentage").ClickAsync();
        await panel.GetByTestId("adjust-percentage-rate").FillAsync("10");
        await panel.GetByTestId("adjust-percentage-base").SelectOptionAsync(new SelectOptionValue { Label = "Home > Wages" });
        await Expect(panel.GetByTestId("adjust-percentage-preview")).ToContainTextAsync("10% of Wages");
        await app.HtmxIdleAsync();
        await panel.GetByTestId("adjust-save").ClickAsync();
        await ItShouldShowBothLinesMoving();

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await Expect(page.GetByTestId("budget-proposal-change-text")).ToHaveTextAsync("Giving: 10% of Wages");
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowBothLinesMoving()
        {
            await Expect(page.GetByText("Staged Giving as 10% of Wages into Tithe first.")).ToBeVisibleAsync();
            await Expect(giving.Nth(2).GetByTestId("budget-line-now")).ToContainTextAsync("2\u00a0000.00");
            await Expect(charity.Nth(2).GetByTestId("budget-line-now")).ToContainTextAsync("1\u00a0000.00");
            await Expect(giving.Nth(1).GetByTestId("budget-line-now")).ToHaveCountAsync(0); // February is frozen
            await app.HtmxIdleAsync();
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task ThePercentageFormAndItsPreviewAreLegibleOnAPhoneInTheDarkTheme()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;
        await HomeAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line").Filter(new() { HasText = "Giving" }).GetByTestId("plan-line-adjust").ClickAsync();
        await panel.GetByTestId("adjust-action-percentage").ClickAsync();
        await panel.GetByTestId("adjust-percentage-rate").FillAsync("10");
        await panel.GetByTestId("adjust-percentage-base").SelectOptionAsync(new SelectOptionValue { Label = "Home > Wages" });

        await Expect(panel.GetByTestId("adjust-percentage-preview")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-save")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // A "Home" category with Wages (income) and Giving (expense), Wages planned at R20 000 from March
    private static async Task HomeAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Percentage Browser Member");

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        CategoryDto home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value;

        async Task<Guid> AddLineAsync(string name, LineDirection direction) =>
            (await lines.AddLineAsync(
                year,
                new AddLineRequest(home.Id, name, direction, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                cancellation)).Value.Id;

        Guid wages = await AddLineAsync("Wages", LineDirection.Income);
        await AddLineAsync("Giving", LineDirection.Expense);
        (await plan.CommitAsync(year, new CommitRequest(3, [new LineAmountDto(wages, 20_000m)]), cancellation)).IsSuccess.ShouldBeTrue();
    }

    // Adds Charity, half of Giving, and an empty proposal, Tithe first
    private static async Task GivingHalvedIntoCharityAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = services.CreateScope();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        PlanDto plan = (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>().GetAsync(year, cancellation))!;
        PlanCategoryDto home = plan.Categories.Single(c => c.Lines.Any(l => l.Name == "Giving"));
        Guid giving = home.Lines.Single(l => l.Name == "Giving").Id;
        LineDto line = (await lines.GetLineAsync(year, giving, cancellation))!;
        LineDto charity = (await lines.AddLineAsync(
            year,
            new AddLineRequest(home.Id, "Charity", LineDirection.Expense, LineType.Fixed, line.Payers, new BeneficiaryDto(Household: true)),
            cancellation)).Value;
        (await lines.EditLineAsync(year, charity.Id, new EditLineRequest(Percentage: new PercentageValue(50m, giving)), cancellation)).IsSuccess.ShouldBeTrue();
        (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
            .CreateAsync(year, new CreateProposalRequest("Tithe first"), cancellation)).IsSuccess.ShouldBeTrue();
    }
}
