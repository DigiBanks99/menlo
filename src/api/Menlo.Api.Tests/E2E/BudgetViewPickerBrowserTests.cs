using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The budget page's view picker in a real browser: choosing a view re-renders the grid and the month strip for it,
/// without a full page load, and the choice is in the address.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetViewPickerBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberPicksTheHouseholdAndThenAPersonAndTheGridFollows()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string anna = await SharedRatesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount").Nth(2);
        await ItShouldShowTheWholePlan();

        await page.GetByTestId("budget-view-button").ClickAsync();
        await page.GetByTestId("budget-view-choice").Filter(new() { HasText = "Household" }).ClickAsync();
        await ItShouldShowTheWholeLine();

        await page.GetByTestId("budget-view-button").ClickAsync();
        await page.GetByTestId("budget-view-choice").Filter(new() { HasText = anna }).ClickAsync();
        await ItShouldShowTheirShare();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowTheWholePlan() =>
            await Expect(rates).ToContainTextAsync(MoneyFormat.Rand(4_000m));

        async Task ItShouldShowTheWholeLine()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&view=household$");
            await Expect(page.GetByTestId("budget-view-choice").Filter(new() { HasText = "Household" })).ToHaveAttributeAsync("aria-current", "true");
            await Expect(rates).ToContainTextAsync(MoneyFormat.Rand(4_000m));
        }

        async Task ItShouldShowTheirShare()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&view=[0-9a-f-]{{36}}$");
            await Expect(rates).ToContainTextAsync(MoneyFormat.Rand(2_000m));
            await Expect(page.GetByTestId("budget-month").Nth(2).GetByTestId("budget-net")).ToContainTextAsync(MoneyFormat.Rand(-2_000m));
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task OnAPhoneThePickerOpensInsideTheScreenAndEscapeClosesIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 });
        IPage page = app.Page;
        await SharedRatesAsync(app.Services, year);
        ILocator button = page.GetByTestId("budget-view-button");
        ILocator menu = page.GetByRole(AriaRole.Group, new() { Name = "Budget view" });

        await page.GotoAsync($"/budgets?year={year}");
        await button.ClickAsync();
        await ItShouldFitTheScreen();

        await page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToBeHiddenAsync();
        await Expect(button).ToBeFocusedAsync();

        async Task ItShouldFitTheScreen()
        {
            await Expect(menu).ToBeVisibleAsync();
            LocatorBoundingBoxResult box = (await menu.BoundingBoxAsync()).ShouldNotBeNull();
            box.X.ShouldBeGreaterThanOrEqualTo(0);
            (box.X + box.Width).ShouldBeLessThanOrEqualTo(390);
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        }
    }

    // A year whose one line, Rates at R4 000 a month from March, is shared by two members; returns the first one's name
    private static async Task<string> SharedRatesAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string name = $"Anna {Guid.NewGuid():N}";
        async Task<User> Member(string displayName) => await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: displayName);
        User anna = await Member(name);
        User ben = await Member($"Ben {Guid.NewGuid():N}");

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        Guid rates = (await lines.AddLineAsync(
            year,
            new AddLineRequest(
                home,
                "Rates",
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(anna.Id.Value, 50), new PayerDto(ben.Id.Value, 50)],
                new BeneficiaryDto(Household: true)),
            cancellation)).Value.Id;
        (await plan.CommitAsync(year, new CommitRequest(3, [new LineAmountDto(rates, 4_000m)]), cancellation)).IsSuccess.ShouldBeTrue();

        return name;
    }
}
