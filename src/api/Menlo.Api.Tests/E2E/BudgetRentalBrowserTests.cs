using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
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

        await page.GotoAsync($"/budgets?year={year}");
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
        await page.GotoAsync($"/budgets?year={year}&edit={home}");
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
