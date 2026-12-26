using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// Deleting a year's budget from the Year tools in a real browser.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetDeleteBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    [Test]
    public async Task AMemberTypesTheYearToDeleteTheBudgetAndCanCreateItAgain()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 1, 15, 10, 0, 0, TimeSpan.Zero)));
        IPage page = app.Page;
        await CreateAsync(app.Services, year);
        ILocator panel = page.GetByTestId("budget-delete-panel");

        await page.GotoAsync($"/budgets?year={year}");
        await page.GetByTestId("budget-rail-year").ClickAsync();
        await page.GetByTestId("budget-delete-open").ClickAsync();
        await Expect(panel.GetByTestId("budget-delete-loses")).ToContainTextAsync("1 category");

        await panel.GetByTestId("budget-delete-year").FillAsync("1999");
        await panel.GetByTestId("budget-delete-confirm").ClickAsync();
        await Expect(panel.GetByTestId("error-budget-delete-year")).ToHaveTextAsync($"Type {year} to delete this budget.");

        await panel.GetByTestId("budget-delete-year").FillAsync($"{year}");
        await panel.GetByTestId("budget-delete-confirm").ClickAsync();
        await Expect(page.GetByText($"The {year} budget is deleted.")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("budget-create-offer")).ToBeVisibleAsync();
        await Expect(panel).ToHaveCountAsync(0);

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    private static async Task CreateAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).IsSuccess.ShouldBeTrue();
    }
}
