using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The budget page's "Who it is for" filter in a real browser: opening the rail section and choosing a tag limits the
/// grid to that tag's lines without a full page load, and "Show every line" brings the rest back.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetWhoBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberFiltersTheGridByWhoALineIsFor()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string tag = await TwoLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator lines = page.GetByTestId("budget-line-row");
        await Expect(lines).ToHaveCountAsync(2);

        await page.GetByTestId("budget-rail-who").ClickAsync();
        await page.GetByTestId("budget-who-choice").Filter(new() { HasText = tag }).ClickAsync();
        await ItShouldShowOnlyTheTagsLine();

        await page.GetByTestId("budget-who-clear").ClickAsync();
        await ItShouldShowEveryLineAgain();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowOnlyTheTagsLine()
        {
            await page.UrlMatchesAsync($"who=tag%3A[0-9a-f-]{{36}}$");
            await Expect(lines).ToHaveCountAsync(1);
            await Expect(lines).ToContainTextAsync("School fees");
            await Expect(page.GetByTestId("budget-who-notice")).ToContainTextAsync(tag);
        }

        async Task ItShouldShowEveryLineAgain()
        {
            await Expect(lines).ToHaveCountAsync(2);
            await Expect(page.GetByTestId("budget-who-notice")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberRenamesATagAndTheLineFormOffersTheNewName()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        string tag = await TwoLinesAsync(app.Services, year);
        string renamed = $"Child B {Guid.NewGuid():N}";
        ILocator who = page.GetByTestId("budget-who");

        await page.GotoAsync($"/budgets?year={year}&panel=who&open=all");
        await who.GetByLabel($"Rename {tag}").ClickAsync();
        await who.GetByTestId("budget-tag-edit-name").FillAsync(renamed);
        await who.GetByTestId("budget-tag-edit-save").ClickAsync();
        await Expect(who.GetByTestId("budget-who-choice").Filter(new() { HasText = renamed })).ToBeVisibleAsync();
        await Expect(who.GetByTestId("budget-who-choice").Filter(new() { HasText = tag })).ToHaveCountAsync(0);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-add-line").ClickAsync();
        await Expect(page.GetByTestId("budget-line-panel").Locator("option").Filter(new() { HasText = renamed })).Not.ToHaveCountAsync(0);

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // A year with Rates for the household and School fees for a new tag; returns the tag's name
    private static async Task<string> TwoLinesAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string name = $"Child A {Guid.NewGuid():N}";

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BeneficiaryTagHandlers tags = scope.ServiceProvider.GetRequiredService<BeneficiaryTagHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        BeneficiaryTagDto tag = (await tags.CreateAsync(name, cancellation)).Value;
        Guid payer = (await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"Anna {Guid.NewGuid():N}")).Id.Value;

        async Task AddAsync(string line, BeneficiaryDto beneficiary) =>
            (await lines.AddLineAsync(
                year,
                new AddLineRequest(home, line, LineDirection.Expense, LineType.Fixed, [new PayerDto(payer, 100)], beneficiary),
                cancellation)).IsSuccess.ShouldBeTrue();

        await AddAsync("Rates", new BeneficiaryDto(Household: true));
        await AddAsync("School fees", new BeneficiaryDto(TagId: tag.Id));

        return name;
    }
}
