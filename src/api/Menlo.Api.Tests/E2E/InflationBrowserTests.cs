using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// A line that follows inflation in a real browser, on a phone: ticked on the year copy page, raised in next year's budget
/// and shown on its Adjust panel.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class InflationBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task ATickedLineGoesUpInNextYearsBudget(ColorScheme scheme)
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(
                new Dictionary<string, string?> { ["Features:Budget"] = "true" },
                new DateTimeOffset(year, 1, 15, 10, 0, 0, TimeSpan.Zero)),
            new ViewportSize { Width = 390, Height = 820 },
            scheme);
        await GlobalVariablesInTests.ClearAsync(app.Services);
        await GlobalVariablesInTests.AddInflationAsync(app.Services, 5m, new DateOnly(year, 1, 1));
        await GroceriesAsync(app.Services, year);
        IPage page = app.Page;
        ILocator line = page.GetByTestId("budget-copy-inflation-line");

        await page.GotoAsync($"/budgets/{year}/copy");
        await Expect(line.GetByTestId("budget-copy-inflation-amount")).ToHaveTextAsync(new Regex(@"R\s6\s000\.00 a month.*R\s6\s300\.00", RegexOptions.Singleline));
        await ItShouldFitTheScreen();
        await line.GetByText("Groceries").ClickAsync();
        await Expect(line.GetByTestId("budget-copy-follows")).ToBeCheckedAsync();
        await page.GetByTestId("budget-copy-confirm").ClickAsync();
        await page.UrlMatchesAsync($"/budgets\\?year={year + 1}");

        (IReadOnlyList<decimal> Months, Guid Category) copy = await LineAsync(app.Services, year + 1);
        copy.Months.ShouldAllBe(amount => amount == 6300m);
        await page.GotoAsync($"/budgets?year={year + 1}&open=all");
        await Expect(page.GetByTestId("budget-frame")).ToContainTextAsync(new Regex(@"R\s6\s300\.00"));

        await page.GotoAsync($"/budgets?year={year + 1}&edit={copy.Category}&open=all");
        await page.GetByTestId("plan-line-adjust").ClickAsync();
        await Expect(page.GetByTestId("budget-adjust-rise")).ToHaveTextAsync(new Regex(@"from R\s6\s000\.00 and 5% inflation"));
        await page.GetByTestId("adjust-action-inflation").ClickAsync();
        await Expect(page.GetByTestId("adjust-inflation-follows")).ToBeCheckedAsync();
        await ItShouldFitTheScreen();
        await page.GetByTestId("budget-adjust-inflation-form").GetByText("Follows inflation").ClickAsync();
        await page.GetByTestId("adjust-save").ClickAsync();
        await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("Groceries doesn't follow inflation.");
        await app.HtmxIdleAsync();
        await Expect(page.GetByTestId("budget-adjust-panel")).ToHaveCountAsync(0);

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldFitTheScreen() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
    }

    [Test]
    [Arguments(ColorScheme.Light)]
    [Arguments(ColorScheme.Dark)]
    public async Task ACorrectedFigureSaysWhatChangedAndTheGridHasTheNewAmounts(ColorScheme scheme)
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(
                new Dictionary<string, string?> { ["Features:Budget"] = "true" },
                new DateTimeOffset(year, 1, 15, 10, 0, 0, TimeSpan.Zero)),
            new ViewportSize { Width = 390, Height = 820 },
            scheme);
        await GlobalVariablesInTests.ClearAsync(app.Services);
        await GlobalVariablesInTests.AddInflationAsync(app.Services, 5m, new DateOnly(year + 1, 1, 1));
        Guid groceries = await GroceriesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetHandlers>().CopyToNextYearAsync(year, new CopyBudgetRequest(null, InflationLines: [groceries]), Cancellation))
                .IsSuccess.ShouldBeTrue();
        }

        IPage page = app.Page;
        await page.GotoAsync("/settings/global-variables?history=inflation-rate");
        await page.GetByTestId("history-edit").ClickAsync();
        await page.GetByTestId("global-variable-percent").FillAsync("4,5");
        await page.GetByTestId("global-variable-form").GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync(new Regex(
            $@"^Inflation rate corrected: 4\.50% from 1 January {year + 1}\. 1 line in the {year + 1} budget changed, R\s360 less for the year\.\s*$"));
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();

        await page.GotoAsync($"/budgets?year={year + 1}&open=all");
        await Expect(page.GetByTestId("budget-frame")).ToContainTextAsync(new Regex(@"R\s6\s270\.00"));

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    private static async Task<Guid> GroceriesAsync(IServiceProvider services, int year)
    {
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Inflation Browser Member");
        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        await budgets.CreateAsync(year, Cancellation);
        CategoryDto food = (await budgets.AddCategoryAsync(year, "Food", null, Cancellation)).Value;
        LineDto groceries = (await scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>().AddLineAsync(
            year,
            new AddLineRequest(food.Id, "Groceries", LineDirection.Expense, LineType.Variable, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>()
            .CommitAsync(year, new CommitRequest(1, [new LineAmountDto(groceries.Id, 6000m)]), Cancellation)).IsSuccess.ShouldBeTrue();
        return groceries.Id;
    }

    private static async Task<(IReadOnlyList<decimal> Months, Guid Category)> LineAsync(IServiceProvider services, int year)
    {
        using IServiceScope scope = services.CreateScope();
        PlanDto plan = (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>().GetAsync(year, Cancellation))!;
        PlanCategoryDto food = plan.Categories.Single();
        return (food.Lines.Single().Months, food.Id);
    }
}
