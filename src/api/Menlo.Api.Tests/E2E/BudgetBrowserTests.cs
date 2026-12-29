using CSharpFunctionalExtensions;
using Menlo.AI.Interfaces;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// The budget page in a real browser, with the current month pinned: creating a year, its categories and lines, and the side rail.
/// </summary>
[ClassDataSource<PostgresApiFixture, BrowserFixture>(Shared = [SharedType.PerTestSession, SharedType.PerTestSession])]
[Category("E2E")]
public sealed class BudgetBrowserTests(PostgresApiFixture fixture, BrowserFixture browser) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    // 15 March of a year, at noon in South Africa
    // A cell holds its planned amount, then its actual under it, which is the plan standing in where nothing is recorded
    private static Regex Planned(string amount) =>
        new($"^{Regex.Escape("R\u00a0" + amount)}(?:\\s*(?:Actual|Stand-in).*)?$", RegexOptions.Singleline);

    private static DateTimeOffset MidMarch(int year) => new(year, 3, 15, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMemberCreatesTheCurrentYearsBudget()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;

        await page.GotoAsync("/budgets");
        await page.GetByTestId("budget-create").ClickAsync();
        await ItShouldShowTheNewYearsBudget();
        await ItShouldSayItIsReady();
        await ItShouldMarkMarchAsTheCurrentMonth();

        await page.GetByTestId("budget-rail-proposals").ClickAsync();
        await ItShouldOpenTheSectionAndKeepItInTheAddress();

        await page.GetByTestId("budget-rail-close").ClickAsync();
        await ItShouldCloseTheSection();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowTheNewYearsBudget()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}$");
            await Expect(page.GetByTestId("budget-title")).ToHaveTextAsync($"{year} budget");
            await Expect(page.GetByTestId("budget-grid")).ToBeVisibleAsync();
        }

        async Task ItShouldSayItIsReady() =>
            await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync($"The {year} budget is ready.");

        async Task ItShouldMarkMarchAsTheCurrentMonth()
        {
            ILocator months = page.GetByTestId("budget-month");
            await Expect(months.Nth(2)).ToHaveAttributeAsync("aria-current", "date");
            await Expect(months.Nth(1)).ToHaveAttributeAsync("data-month", "frozen");
            string march = await months.Nth(2).EvaluateAsync<string>("tile => getComputedStyle(tile).boxShadow");
            string april = await months.Nth(3).EvaluateAsync<string>("tile => getComputedStyle(tile).boxShadow");
            march.ShouldNotBe(april);
        }

        async Task ItShouldOpenTheSectionAndKeepItInTheAddress()
        {
            await Expect(page.GetByTestId("budget-rail-panel")).ToContainTextAsync("No proposals yet");
            await Expect(page.GetByTestId("budget-rail-proposals")).ToHaveAttributeAsync("aria-expanded", "true");
            await page.UrlMatchesAsync($"/budgets\\?year={year}&panel=proposals$");
        }

        async Task ItShouldCloseTheSection()
        {
            await Expect(page.GetByTestId("budget-rail-panel")).ToHaveCountAsync(0);
            await page.UrlMatchesAsync($"/budgets\\?year={year}$");
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task ClickingASectionsChevronFoldsItToItsTotalAndItStaysFoldedAfterAReload()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 1440, Height = 900 });
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator expenseRows = page.Locator("[data-testid='budget-category-row'][data-section='expense']");
        ILocator toggle = page.GetByTestId("budget-section-heading").Filter(new() { Has = page.Locator("[data-testid='budget-section-name']", new() { HasTextString = "Expenses" }) }).GetByTestId("budget-section-toggle");
        await Expect(expenseRows.First).ToBeVisibleAsync();

        await toggle.ClickAsync();
        await app.HtmxIdleAsync();
        await ItShouldHaveFoldedTheSectionToItsTotal();

        await page.ReloadAsync();
        await ItShouldHaveFoldedTheSectionToItsTotal();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldHaveFoldedTheSectionToItsTotal()
        {
            page.Url.ShouldContain("fold=expenses");
            await Expect(expenseRows).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-section-total").Filter(new() { HasText = "Expenses total" }).GetByTestId("budget-section-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        }

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task TheBudgetFrameKeepsTheStripAboveAndTheRailInsideTheGridCard()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 1440, Height = 900 });
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator strip = page.GetByTestId("budget-month-strip");
        ILocator card = page.GetByTestId("budget-card");
        ILocator rail = page.GetByTestId("budget-rail");
        ILocator panel = page.GetByTestId("budget-rail-panel");
        await Expect(card).ToBeVisibleAsync();

        await ItShouldShowTheYearTileInFull();
        await ItShouldKeepTheStripOutsideAndAboveTheCard();
        await ItShouldPinTheRailToTheCardsLeftEdgeAtItsFullHeight();

        await page.GetByTestId("budget-rail-key").ClickAsync();
        await ItShouldOpenAFrostedPanelOverTheGridInsideTheCard();

        await page.Keyboard.PressAsync("Escape");
        await Expect(panel).ToHaveCountAsync(0);

        await page.GetByTestId("budget-rail-key").ClickAsync();
        await Expect(panel).ToBeVisibleAsync();
        await page.GetByTestId("budget-title").ClickAsync();
        await Expect(panel).ToHaveCountAsync(0);

        await page.GetByTestId("budget-rail-key").ClickAsync();
        await Expect(panel).ToBeVisibleAsync();
        // The swap replaced the element under the pointer, so rest it on the panel first: leaving is then a move out of
        // the panel, as it is for a person
        await panel.HoverAsync();
        await page.Mouse.MoveAsync(5, 5);
        await Expect(panel).ToHaveCountAsync(0);

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowTheYearTileInFull()
        {
            LocatorBoundingBoxResult? tile = await page.GetByTestId("budget-month-year").BoundingBoxAsync();
            LocatorBoundingBoxResult? bounds = await strip.BoundingBoxAsync();
            tile.ShouldNotBeNull();
            bounds.ShouldNotBeNull();
            (tile.X + tile.Width).ShouldBeLessThanOrEqualTo(bounds.X + bounds.Width + 1);
            (tile.X + tile.Width).ShouldBeLessThanOrEqualTo(1440);
            bool scrolls = await strip.EvaluateAsync<bool>("element => element.scrollWidth > element.clientWidth");
            scrolls.ShouldBeFalse();
        }

        async Task ItShouldKeepTheStripOutsideAndAboveTheCard()
        {
            LocatorBoundingBoxResult? stripBox = await strip.BoundingBoxAsync();
            LocatorBoundingBoxResult? cardBox = await card.BoundingBoxAsync();
            (stripBox!.Y + stripBox.Height).ShouldBeLessThanOrEqualTo(cardBox!.Y);
            (await card.GetByTestId("budget-month-strip").CountAsync()).ShouldBe(0);
            (await card.GetByTestId("budget-actuals-legend").CountAsync()).ShouldBe(0);
        }

        async Task ItShouldPinTheRailToTheCardsLeftEdgeAtItsFullHeight()
        {
            LocatorBoundingBoxResult? railBox = await rail.BoundingBoxAsync();
            LocatorBoundingBoxResult? cardBox = await card.BoundingBoxAsync();
            railBox!.X.ShouldBeInRange(cardBox!.X, cardBox.X + 4);
            railBox.Y.ShouldBeInRange(cardBox.Y, cardBox.Y + 4);
            (cardBox.Y + cardBox.Height - (railBox.Y + railBox.Height)).ShouldBeInRange(0, 4);
        }

        async Task ItShouldOpenAFrostedPanelOverTheGridInsideTheCard()
        {
            await Expect(panel).ToBeVisibleAsync();
            LocatorBoundingBoxResult? panelBox = await panel.BoundingBoxAsync();
            LocatorBoundingBoxResult? cardBox = await card.BoundingBoxAsync();
            LocatorBoundingBoxResult? railBox = await rail.BoundingBoxAsync();
            panelBox!.X.ShouldBeGreaterThanOrEqualTo(railBox!.X + railBox.Width - 1);
            (panelBox.X + panelBox.Width).ShouldBeLessThanOrEqualTo(cardBox!.X + cardBox.Width);
            panelBox.Width.ShouldBe(384, 2);
            string blur = await panel.EvaluateAsync<string>("element => getComputedStyle(element).backdropFilter");
            blur.ShouldContain("blur(10px)");
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberBuildsTheCategoriesOfAYear()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        ILocator rows = page.GetByTestId("budget-category-row");

        await page.GotoAsync("/budgets");
        await page.GetByTestId("budget-create").ClickAsync();
        await Expect(page.GetByTestId("budget-grid-empty")).ToBeVisibleAsync();

        await AddCategory("Home");
        await ItShouldShowTheCategory();

        await page.GetByTestId("budget-rail-close").ClickAsync();
        await rows.First.GetByTestId("budget-category-edit").ClickAsync();
        await page.GetByTestId("budget-category-add-child").ClickAsync();
        await ItShouldChooseHomeAsTheParent();
        await AddCategory("Electricity");
        await ItShouldShowTheSubcategoryIndentedUnderHome();

        await AddCategory("home");
        await ItShouldRefuseANameThatIsTaken();

        await AddCategory("Home Insurance");
        await ItShouldKeepTheCategoriesAfterAReload();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task AddCategory(string name)
        {
            if (await page.GetByTestId("category-name").CountAsync() == 0)
            {
                await page.GetByTestId("budget-rail-year").ClickAsync();
            }

            await page.GetByTestId("category-name").FillAsync(name);
            await page.GetByTestId("category-add").ClickAsync();
        }

        async Task ItShouldShowTheCategory()
        {
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First).ToContainTextAsync("Home");
            await Expect(page.GetByTestId("budget-grid-empty")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("category-name")).ToHaveValueAsync(string.Empty);
        }

        async Task ItShouldChooseHomeAsTheParent() =>
            await Expect(page.GetByTestId("category-parent").Locator("option:checked")).ToHaveTextAsync("Home");

        async Task ItShouldShowTheSubcategoryIndentedUnderHome()
        {
            await Expect(rows).ToHaveCountAsync(2);
            await Expect(rows.Nth(1)).ToHaveAttributeAsync("data-level", "child");
            await Expect(rows.Nth(1)).ToContainTextAsync("Electricity");
            float top = await rows.Nth(0).GetByTestId("budget-category-name").EvaluateAsync<float>("name => name.getBoundingClientRect().left");
            float child = await rows.Nth(1).GetByTestId("budget-category-name").EvaluateAsync<float>("name => name.getBoundingClientRect().left");
            child.ShouldBeGreaterThan(top);
        }

        async Task ItShouldRefuseANameThatIsTaken()
        {
            await Expect(page.GetByTestId("error-category-name")).ToContainTextAsync("There is already a category called \"home\" here.");
            await Expect(page.GetByTestId("category-name")).ToHaveValueAsync("home");
            await Expect(rows).ToHaveCountAsync(2);
        }

        async Task ItShouldKeepTheCategoriesAfterAReload()
        {
            await Expect(rows).ToHaveCountAsync(3);
            await page.ReloadAsync();
            await Expect(rows).ToHaveCountAsync(3);
            await Expect(page.GetByTestId("budget-category-name")).ToHaveTextAsync(["Home", "Electricity", "Home Insurance"]);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberReadsWhatFollowsATriggerRemovesItAndThenTheTrigger()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        ILocator adjust = page.GetByTestId("budget-adjust-panel");
        string triggers = $"/budgets?year={year}&panel=triggers&open=all";
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        Guid category = await FollowedTriggerAsync(app.Services, year);

        await page.GotoAsync(triggers);
        await page.GetByTestId("budget-trigger-remove").ClickAsync();
        await Expect(page.GetByText("New job can't be removed yet: changes on Salary follow it. Remove those first.")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("budget-trigger")).ToHaveCountAsync(1);

        await page.GotoAsync($"/budgets?year={year}&edit={category}&open=all");
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").ClickAsync();
        await adjust.GetByTestId("adjust-action-conditional").ClickAsync();
        await adjust.GetByTestId("adjust-conditional-change-remove").ClickAsync();
        await Expect(adjust.GetByTestId("adjust-conditional-change")).ToHaveCountAsync(0);

        await page.GotoAsync(triggers);
        await page.GetByTestId("budget-trigger-remove").ClickAsync();
        await Expect(page.GetByText("Removed New job.")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("budget-triggers-empty")).ToBeVisibleAsync();

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // A year with a Salary line that goes up 10% with the trigger New job; returns the line's category
    private static async Task<Guid> FollowedTriggerAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        User member = await UserApiTestData.ProvisionUserAsync(
            services, externalId: $"external-{Guid.NewGuid():N}", email: $"member-{Guid.NewGuid():N}@menlo.app", displayName: "Trigger Member");
        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid category = (await budgets.AddCategoryAsync(year, "Income", null, cancellation)).Value.Id;
        Guid salary = (await scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>().AddLineAsync(
            year,
            new AddLineRequest(category, "Salary", LineDirection.Income, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            cancellation)).Value.Id;
        (await plan.CommitAsync(year, new CommitRequest(3, [new LineAmountDto(salary, 20_000m)]), cancellation)).IsSuccess.ShouldBeTrue();
        Guid trigger = (await scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>()
            .AddAsync(year, new AddTriggerRequest("New job", 6), cancellation)).Value.Id;
        (await plan.AddConditionalChangeAsync(year, salary, new ConditionalChangeRequest(trigger, 10m, null), cancellation)).IsSuccess.ShouldBeTrue();

        return category;
    }

    [Test]
    public async Task AMemberAddsMovesRealizesAndPutsBackATriggerInTheRail()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        ILocator rows = page.GetByTestId("budget-trigger");

        await page.GotoAsync("/budgets");
        await page.GetByTestId("budget-create").ClickAsync();
        await page.GetByTestId("budget-rail-triggers").ClickAsync();
        await ItShouldSayThereAreNoTriggersYet();

        await AddTrigger("   ", "6");
        await ItShouldRefuseABlankName();

        await AddTrigger("New school", "6");
        await ItShouldListTheTriggerAsExpectedInJune();

        await rows.First.GetByTestId("budget-trigger-edit").ClickAsync();
        await page.GetByTestId("budget-trigger-edit-name").FillAsync("");
        await page.GetByTestId("budget-trigger-edit-save").ClickAsync();
        await ItShouldRefuseABlankNameWhileEditing();

        await page.GetByTestId("budget-trigger-edit-cancel").ClickAsync();
        await ItShouldBringBackTheUnchangedRow();

        await rows.First.GetByTestId("budget-trigger-edit").ClickAsync();
        await page.GetByTestId("budget-trigger-edit-name").FillAsync("Big school");
        await page.GetByTestId("budget-trigger-edit-month").SelectOptionAsync("9");
        await page.GetByTestId("budget-trigger-edit-save").ClickAsync();
        await ItShouldShowTheTriggerRenamedAndMovedToSeptember();

        await rows.First.GetByTestId("budget-trigger-realize").ClickAsync();
        await ItShouldShowTheTriggerAsHappenedWithOnlyTheNotHappenedButton();

        await page.ReloadAsync();
        await ItShouldKeepTheTriggerAfterAReload();

        await rows.First.GetByTestId("budget-trigger-not-happened").ClickAsync();
        await app.HtmxIdleAsync();
        await ItShouldShowTheTriggerExpectedAgainWithItsButtons();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task AddTrigger(string name, string month)
        {
            await page.GetByTestId("budget-trigger-name-input").FillAsync(name);
            await page.GetByTestId("budget-trigger-month-input").SelectOptionAsync(month);
            await page.GetByTestId("budget-trigger-add").ClickAsync();
        }

        async Task ItShouldSayThereAreNoTriggersYet()
        {
            await Expect(page.GetByTestId("budget-triggers-empty")).ToContainTextAsync("No triggers yet");
            await Expect(page.GetByTestId("budget-trigger-month-input").Locator("option")).ToHaveTextAsync(
                Enumerable.Range(3, 10).Select(month => $"{new DateOnly(year, month, 1):MMMM yyyy}").ToArray());
        }

        async Task ItShouldRefuseABlankName()
        {
            await Expect(page.GetByTestId("error-trigger-add-name")).ToContainTextAsync("A trigger needs a name");
            await Expect(page.GetByTestId("budget-trigger-month-input")).ToHaveValueAsync("6");
            await Expect(rows).ToHaveCountAsync(0);
        }

        async Task ItShouldListTheTriggerAsExpectedInJune()
        {
            await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("Added New school.");
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-trigger-name")).ToHaveTextAsync("New school");
            await Expect(rows.First.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"June {year}");
            await Expect(rows.First.GetByTestId("budget-trigger-state")).ToHaveTextAsync("Expected");
            await Expect(page.GetByTestId("budget-trigger-name-input")).ToHaveValueAsync(string.Empty);
            await Expect(page.GetByTestId("budget-triggers-empty")).ToHaveCountAsync(0);
            await page.UrlMatchesAsync($"/budgets\\?year={year}&panel=triggers$");
        }

        async Task ItShouldRefuseABlankNameWhileEditing()
        {
            await Expect(page.GetByTestId("budget-trigger-editing").GetByTestId("error-trigger-name-" + await EditedId())).ToContainTextAsync("A trigger needs a name");
            await Expect(page.GetByTestId("budget-trigger-edit-month")).ToHaveValueAsync("6");
        }

        async Task ItShouldBringBackTheUnchangedRow()
        {
            await Expect(page.GetByTestId("budget-trigger-editing")).ToHaveCountAsync(0);
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-trigger-name")).ToHaveTextAsync("New school");
            await Expect(rows.First.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"June {year}");
        }

        async Task ItShouldShowTheTriggerRenamedAndMovedToSeptember()
        {
            await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("Saved Big school.");
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-trigger-name")).ToHaveTextAsync("Big school");
            await Expect(rows.First.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"September {year}");
            await Expect(page.GetByTestId("budget-trigger-editing")).ToHaveCountAsync(0);
        }

        async Task ItShouldShowTheTriggerAsHappenedWithOnlyTheNotHappenedButton()
        {
            await Expect(rows.First.GetByTestId("budget-trigger-state")).ToHaveTextAsync("Happened");
            await Expect(rows.First.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"September {year}");
            await Expect(rows.First.GetByTestId("budget-trigger-edit")).ToHaveCountAsync(0);
            await Expect(rows.First.GetByTestId("budget-trigger-realize")).ToHaveCountAsync(0);
            await Expect(rows.First.GetByTestId("budget-trigger-not-happened")).ToHaveCountAsync(1);
        }

        async Task ItShouldShowTheTriggerExpectedAgainWithItsButtons()
        {
            await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("Big school is expected again.");
            await Expect(rows.First.GetByTestId("budget-trigger-state")).ToHaveTextAsync("Expected");
            await Expect(rows.First.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"September {year}");
            await Expect(rows.First.GetByTestId("budget-trigger-edit")).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-trigger-realize")).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-trigger-not-happened")).ToHaveCountAsync(0);
        }

        async Task ItShouldKeepTheTriggerAfterAReload()
        {
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-trigger-state")).ToHaveTextAsync("Happened");
        }

        async Task<string> EditedId()
        {
            string? name = await page.GetByTestId("budget-trigger-edit-name").GetAttributeAsync("id");
            return name!["trigger-name-".Length..];
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberCreatesRenamesAndDismissesAProposalInTheRail()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        ILocator rows = page.GetByTestId("budget-proposal");
        string? confirmation = null;
        page.Dialog += (_, dialog) =>
        {
            confirmation = dialog.Message;
            _ = dialog.AcceptAsync();
        };

        await page.GotoAsync("/budgets");
        await page.GetByTestId("budget-create").ClickAsync();
        await page.GetByTestId("budget-rail-proposals").ClickAsync();
        await ItShouldSayThereAreNoProposalsYet();

        await CreateProposal("   ");
        await ItShouldRefuseABlankName();

        await CreateProposal("New school");
        await Expect(rows).ToHaveCountAsync(1);
        await CreateProposal("Holiday");
        await ItShouldListTheProposalsByName();

        await rows.Nth(1).GetByTestId("budget-proposal-edit").ClickAsync();
        await page.GetByTestId("budget-proposal-edit-name").FillAsync("");
        await page.GetByTestId("budget-proposal-edit-save").ClickAsync();
        await ItShouldRefuseABlankNameWhileRenaming();

        await page.GetByTestId("budget-proposal-edit-cancel").ClickAsync();
        await ItShouldBringBackTheUnchangedRow();

        await rows.Nth(1).GetByTestId("budget-proposal-edit").ClickAsync();
        await page.GetByTestId("budget-proposal-edit-name").FillAsync("Big school");
        await page.GetByTestId("budget-proposal-edit-save").ClickAsync();
        await ItShouldShowTheProposalRenamed();

        await rows.Nth(1).GetByTestId("budget-proposal-dismiss").ClickAsync();
        await ItShouldAskBeforeDismissingAndDismissOnlyThatProposal();

        await page.ReloadAsync();
        await ItShouldKeepTheRemainingProposalAfterAReload();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task CreateProposal(string name)
        {
            await page.GetByTestId("budget-proposal-name-input").FillAsync(name);
            await page.GetByTestId("budget-proposal-add").ClickAsync();
        }

        async Task ItShouldSayThereAreNoProposalsYet() =>
            await Expect(page.GetByTestId("budget-proposals-empty")).ToContainTextAsync("No proposals yet");

        async Task ItShouldRefuseABlankName()
        {
            await Expect(page.GetByTestId("error-proposal-add-name")).ToContainTextAsync("A proposal needs a name");
            await Expect(rows).ToHaveCountAsync(0);
        }

        async Task ItShouldListTheProposalsByName()
        {
            await Expect(rows).ToHaveCountAsync(2);
            await Expect(page.GetByTestId("budget-proposal-name")).ToHaveTextAsync(["Holiday", "New school"]);
            await Expect(page.GetByTestId("budget-proposal-changes")).ToHaveTextAsync(["No changes yet", "No changes yet"]);
            await Expect(page.GetByTestId("budget-proposal-name-input")).ToHaveValueAsync(string.Empty);
            await Expect(page.GetByTestId("budget-proposals-empty")).ToHaveCountAsync(0);
            await page.UrlMatchesAsync($"/budgets\\?year={year}&panel=proposals$");
        }

        async Task ItShouldRefuseABlankNameWhileRenaming()
        {
            string? name = await page.GetByTestId("budget-proposal-edit-name").GetAttributeAsync("id");
            await Expect(page.GetByTestId("budget-proposal-editing").GetByTestId("error-" + name)).ToContainTextAsync("A proposal needs a name");
        }

        async Task ItShouldBringBackTheUnchangedRow()
        {
            await Expect(page.GetByTestId("budget-proposal-editing")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-proposal-name")).ToHaveTextAsync(["Holiday", "New school"]);
        }

        async Task ItShouldShowTheProposalRenamed()
        {
            await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("Saved Big school.");
            await Expect(page.GetByTestId("budget-proposal-name")).ToHaveTextAsync(["Big school", "Holiday"]);
            await Expect(page.GetByTestId("budget-proposal-editing")).ToHaveCountAsync(0);
        }

        async Task ItShouldAskBeforeDismissingAndDismissOnlyThatProposal()
        {
            await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("Dismissed Holiday.");
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-proposal-name")).ToHaveTextAsync("Big school");
            confirmation.ShouldNotBeNull().ShouldContain("Holiday");
        }

        async Task ItShouldKeepTheRemainingProposalAfterAReload()
        {
            await Expect(rows).ToHaveCountAsync(1);
            await Expect(rows.First.GetByTestId("budget-proposal-name")).ToHaveTextAsync("Big school");
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberWorksOnAProposalAndTheirSavesAreStagedIntoIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("New school"), TestContext.Current!.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        ILocator banner = page.GetByTestId("budget-work-banner");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator form = page.GetByTestId("budget-plan-form");
        ILocator panel = page.GetByTestId("budget-line-panel");

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await ItShouldShowNoBanner();

        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await ItShouldShowTheBannerAndMarkTheProposal();

        // The rail's panel sits over the grid: close it, and the banner stays
        await page.GetByTestId("budget-rail-close").ClickAsync();
        await Expect(page.GetByTestId("budget-rail-panel")).ToHaveCountAsync(0);
        await Expect(banner).ToContainTextAsync("Working on New school");

        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await form.GetByLabel("Rates", new() { Exact = true }).FillAsync("2000");
        await form.GetByTestId("plan-from-month").SelectOptionAsync("4");
        await app.HtmxIdleAsync();
        await Expect(form.GetByLabel("Rates", new() { Exact = true })).ToHaveValueAsync("2000");
        await form.GetByTestId("plan-save").ClickAsync();
        await ItShouldStrikeThroughThePlansAmountFromApril();

        await form.GetByTestId("plan-line-edit").First.ClickAsync();
        await panel.GetByTestId("line-name").FillAsync("Municipal rates");
        await panel.GetByTestId("line-save").ClickAsync();
        await ItShouldRefuseToRenameTheLine();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();

        await banner.GetByTestId("budget-work-stop").ClickAsync();
        await ItShouldShowThePlanAgain();

        await page.ReloadAsync();
        await ItShouldShowNoBanner();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowNoBanner()
        {
            await Expect(page.GetByTestId("budget-grid")).ToBeVisibleAsync();
            await Expect(banner).ToHaveCountAsync(0);
        }

        async Task ItShouldShowTheBannerAndMarkTheProposal()
        {
            await Expect(banner).ToContainTextAsync("Working on New school");
            await Expect(page.GetByTestId("budget-proposal-working")).ToHaveTextAsync("Working on it");
            await Expect(page.GetByTestId("budget-proposal-stop")).ToBeVisibleAsync();
        }

        async Task ItShouldStrikeThroughThePlansAmountFromApril()
        {
            await Expect(page.GetByText($"Staged Home from April {year} into New school.")).ToBeVisibleAsync();
            await Expect(rates.Nth(2)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates.Nth(3).GetByTestId("budget-line-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(rates.Nth(3).GetByTestId("budget-line-now")).ToContainTextAsync("2\u00a0000.00");
            await Expect(rates.Nth(11).GetByTestId("budget-line-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(banner).ToBeVisibleAsync();
        }

        async Task ItShouldRefuseToRenameTheLine()
        {
            await Expect(panel.GetByTestId("budget-line-form-error"))
                .ToContainTextAsync("Changing a line can't go into a proposal. Stop working on New school to save it to the plan.");
        }

        async Task ItShouldShowThePlanAgain()
        {
            await Expect(page.GetByText("Stopped working on New school. Saves go to the plan.")).ToBeVisibleAsync();
            await Expect(banner).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(rates.Nth(3)).ToHaveTextAsync(Planned("1\u00a0800.00"));
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberTriesOutAOneMonthCostAndAnExtraIncomeInAProposalAndCommitsIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("Holiday"), TestContext.Current!.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        ILocator RowOf(string name) =>
            page.GetByTestId("budget-line-row").Filter(new() { HasText = name }).GetByTestId("budget-line-amount");
        ILocator nets = page.GetByTestId("budget-net-amount");
        ILocator form = page.GetByTestId("budget-plan-form");
        ILocator adjust = page.GetByTestId("budget-adjust-panel");
        ILocator line = page.GetByTestId("budget-line-panel");
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on Holiday");
        await page.GetByTestId("budget-rail-close").ClickAsync();

        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await form.GetByTestId("plan-line-adjust").First.ClickAsync();
        await adjust.GetByTestId("adjust-action-one-month").ClickAsync();
        await adjust.GetByTestId("adjust-one-month").SelectOptionAsync("3");
        await adjust.GetByTestId("adjust-amount").FillAsync("2500");
        await adjust.GetByTestId("adjust-save").ClickAsync();
        await ItShouldPreviewTheCostInMarchAlone();

        await form.GetByTestId("plan-add-line").ClickAsync();
        await line.GetByTestId("line-name").FillAsync("Side job");
        await line.GetByTestId("line-direction").SelectOptionAsync("income");
        await line.GetByTestId("line-payer").SelectOptionAsync(new SelectOptionValue { Label = "Budget Browser Member" });
        await line.GetByTestId("line-save").ClickAsync();
        await Expect(page.GetByText("Staged Side job into Holiday.")).ToBeVisibleAsync();
        await Expect(RowOf("Side job")).ToHaveCountAsync(12);
        await app.HtmxIdleAsync();

        await form.GetByLabel("Side job (Income)", new() { Exact = true }).FillAsync("1000");
        await form.GetByTestId("plan-save").ClickAsync();
        await ItShouldRaiseEachMonthsNetByTheIncome();

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-commit").ClickAsync();
        await ItShouldHavePutBothInThePlan();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldPreviewTheCostInMarchAlone()
        {
            await Expect(page.GetByText($"Staged Rates for March {year} only into Holiday.")).ToBeVisibleAsync();
            await Expect(RowOf("Rates").Nth(2).GetByTestId("budget-line-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(RowOf("Rates").Nth(2).GetByTestId("budget-line-now")).ToContainTextAsync("2\u00a0500.00");
            await Expect(RowOf("Rates").Nth(3).GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(nets.Nth(2).GetByTestId("budget-net-now")).ToContainTextAsync("3\u00a0150.00");
            await Expect(nets.Nth(3).GetByTestId("budget-net-was")).ToHaveCountAsync(0);
            await app.HtmxIdleAsync();
        }

        async Task ItShouldRaiseEachMonthsNetByTheIncome()
        {
            await Expect(nets.Nth(2).GetByTestId("budget-net-now")).ToContainTextAsync("2\u00a0150.00");
            await Expect(nets.Nth(3).GetByTestId("budget-net-now")).ToContainTextAsync("1\u00a0450.00");
            await app.HtmxIdleAsync();
        }

        async Task ItShouldHavePutBothInThePlan()
        {
            await Expect(page.GetByTestId("budget-proposals-empty")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(RowOf("Rates").Nth(2)).ToContainTextAsync("2\u00a0500.00");
            await Expect(RowOf("Rates").Nth(3)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(RowOf("Side job").Nth(3)).ToHaveTextAsync(Planned("1\u00a0000.00"));
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberTriesOutASeasonalVariationInAProposalAndCommitsIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("Winter"), TestContext.Current!.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator adjust = page.GetByTestId("budget-adjust-panel");
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on Winter");
        await page.GetByTestId("budget-rail-close").ClickAsync();

        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await adjust.GetByTestId("adjust-action-seasonal").ClickAsync();
        await adjust.GetByLabel("June", new() { Exact = true }).CheckAsync();
        await adjust.GetByLabel("July", new() { Exact = true }).CheckAsync();
        await adjust.GetByTestId("adjust-seasonal-kind").SelectOptionAsync("amount");
        await adjust.GetByTestId("adjust-seasonal-value").FillAsync("400");
        await adjust.GetByTestId("adjust-save").ClickAsync();
        await ItShouldPreviewItInItsMonthsAlone();

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-commit").ClickAsync();
        await ItShouldHavePutItInThePlan();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldPreviewItInItsMonthsAlone()
        {
            await Expect(page.GetByText("Staged a seasonal variation on Rates in June and July into Winter.")).ToBeVisibleAsync();
            await Expect(rates.Nth(5).GetByTestId("budget-line-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(rates.Nth(5).GetByTestId("budget-line-now")).ToContainTextAsync("2\u00a0200.00");
            await Expect(rates.Nth(6).GetByTestId("budget-line-now")).ToContainTextAsync("2\u00a0200.00");
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(2);
            await app.HtmxIdleAsync();
        }

        async Task ItShouldHavePutItInThePlan()
        {
            await Expect(page.GetByTestId("budget-proposals-empty")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(rates.Nth(5)).ToContainTextAsync("2\u00a0200.00");
            await Expect(rates.Nth(7)).ToContainTextAsync("1\u00a0800.00");
        }
    }

    [Test]
    public async Task AMemberTriesOutRemovingAYearlyChangeInAProposalAndCommitsIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid line = (await plan.GetAsync(year, cancellation))!.Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            (await plan.AddYearlyChangeAsync(year, line, new YearlyChangeRequest(7, 10m, null), cancellation)).IsSuccess.ShouldBeTrue();
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("No rise"), cancellation)).IsSuccess.ShouldBeTrue();
        }

        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator adjust = page.GetByTestId("budget-adjust-panel");
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on No rise");
        await page.GetByTestId("budget-rail-close").ClickAsync();

        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await adjust.GetByTestId("adjust-action-yearly").ClickAsync();
        await adjust.GetByTestId("adjust-yearly-change-remove").ClickAsync();
        await ItShouldPreviewTheLaterMonthsWithoutTheRise();

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await Expect(page.GetByText("Rates: removes +10% every year from July")).ToBeVisibleAsync();
        await page.GetByTestId("budget-proposal-commit").ClickAsync();
        await ItShouldHaveTakenItOutOfThePlan();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldPreviewTheLaterMonthsWithoutTheRise()
        {
            await Expect(page.GetByText("Staged removing the yearly change on Rates into No rise.")).ToBeVisibleAsync();
            await Expect(rates.Nth(6).GetByTestId("budget-line-was")).ToContainTextAsync("1\u00a0980.00");
            await Expect(rates.Nth(6).GetByTestId("budget-line-now")).ToContainTextAsync("1\u00a0800.00");
            await Expect(rates.Nth(11).GetByTestId("budget-line-now")).ToContainTextAsync("1\u00a0800.00");
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(6);
            await app.HtmxIdleAsync();
        }

        async Task ItShouldHaveTakenItOutOfThePlan()
        {
            await Expect(page.GetByTestId("budget-proposals-empty")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(rates.Nth(6)).ToHaveTextAsync(Planned("1\u00a0800.00"));
        }
    }

    [Test]
    public async Task AMemberWorkingOnAProposalSeesItsChangeInTheMonthTableWithTheStoredPlanStruckThrough()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("New school"), TestContext.Current!.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        ILocator form = page.GetByTestId("budget-plan-form");
        ILocator rates = page.GetByTestId("budget-month-line").Filter(new() { HasText = "Rates" });

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on New school");
        await page.GetByTestId("budget-rail-close").ClickAsync();
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await form.GetByLabel("Rates", new() { Exact = true }).FillAsync("2000");
        await form.GetByTestId("plan-from-month").SelectOptionAsync("4");
        await app.HtmxIdleAsync();
        await form.GetByTestId("plan-save").ClickAsync();
        await Expect(page.GetByText($"Staged Home from April {year} into New school.")).ToBeVisibleAsync();
        // The toast arrives with an HX-Location that reloads the frame in a second request, which the month links'
        // hx-sync doesn't cover: a month opened while it is in flight targets the frame it replaces, and is lost
        await app.HtmxIdleAsync();

        await page.GetByTestId("budget-month-link").Nth(3).ClickAsync();
        await ItShouldShowTheNewPlanWithTheStoredPlanStruckThrough();

        await page.GetByTestId("budget-month-link").Nth(1).ClickAsync();
        await ItShouldShowOnlyStoredFiguresInAFrozenMonth();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowTheNewPlanWithTheStoredPlanStruckThrough()
        {
            await Expect(page.GetByTestId("budget-month-table-title")).ToHaveTextAsync($"April {year}");
            await Expect(rates.GetByTestId("budget-month-planned-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(rates.GetByTestId("budget-month-planned")).ToContainTextAsync("2\u00a0000.00");
            await Expect(page.GetByTestId("budget-month-net").GetByTestId("budget-month-planned-was")).ToBeVisibleAsync();
        }

        async Task ItShouldShowOnlyStoredFiguresInAFrozenMonth()
        {
            await Expect(page.GetByTestId("budget-month-table-title")).ToHaveTextAsync($"February {year}");
            await Expect(page.GetByTestId("budget-month-planned-was")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberSwitchesOnAProposalThatMovesALineBetweenPayersAndSeesEachPayersShareAndNetMove()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        User member = await HomeWithLinesAsync(app.Services, year);
        User other = await UserApiTestData.ProvisionUserAsync(
            app.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"other-{Guid.NewGuid():N}@menlo.app",
            displayName: "Other Payer");
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Rates").Id;
            ProposalDto proposal = (await proposals.CreateAsync(year, new CreateProposalRequest("Other pays rates"), cancellation)).Value;
            (await proposals.StageAsync(
                year,
                proposal.Id,
                new StageProposalChangeRequest(ProposalChangeKind.PayersChange, rates, 4, 0m, Payers: [new PayerDto(other.Id.Value, 100)]),
                cancellation)).IsSuccess.ShouldBeTrue();
        }

        ILocator rates2 = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator nets = page.GetByTestId("budget-month").GetByTestId("budget-net");

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-on-button").ClickAsync();
        await Expect(page.GetByTestId("budget-preview-banner")).ToContainTextAsync("Previewing Other pays rates");

        await ChooseViewAsync(member, "Budget Browser Member");
        await ItShouldMoveTheShareAwayFromTheFirstPayer();

        await ChooseViewAsync(other, "Other Payer");
        await ItShouldMoveTheShareToTheSecondPayer();

        await ChooseViewAsync(null, "Household");
        await ItShouldLeaveTheHouseholdAlone();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        // Members of other browser tests share the database and the display name, so a member is chosen by id
        async Task ChooseViewAsync(User? who, string name)
        {
            await page.GetByTestId("budget-view-button").ClickAsync();
            ILocator choices = page.GetByTestId("budget-view-choice");
            ILocator choice = who is null
                ? choices.Filter(new() { HasText = name }).First
                : page.Locator($"[data-testid=budget-view-choice][href*='view={who.Id.Value}']");
            await choice.ClickAsync();
            await Expect(page.GetByTestId("budget-view-current")).ToHaveTextAsync(name);
        }

        async Task ItShouldMoveTheShareAwayFromTheFirstPayer()
        {
            await Expect(rates2.Nth(3).GetByTestId("budget-line-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(rates2.Nth(3).GetByTestId("budget-line-now")).ToContainTextAsync("0.00");
            await Expect(rates2.Nth(2).GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(nets.Nth(3).GetByTestId("budget-net-was")).ToBeVisibleAsync();
            await Expect(nets.Nth(2).GetByTestId("budget-net-was")).ToHaveCountAsync(0);
        }

        async Task ItShouldMoveTheShareToTheSecondPayer()
        {
            await Expect(rates2.Nth(3).GetByTestId("budget-line-was")).ToContainTextAsync("0.00");
            await Expect(rates2.Nth(3).GetByTestId("budget-line-now")).ToContainTextAsync("1\u00a0800.00");
            await Expect(nets.Nth(3).GetByTestId("budget-net-was")).ToBeVisibleAsync();
        }

        async Task ItShouldLeaveTheHouseholdAlone()
        {
            await Expect(rates2.Nth(3)).ToContainTextAsync("1\u00a0800.00");
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-net-was")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberOpensAMonthInAPayersViewWhileAProposalIsOnAndSeesThePayersPreviewedFigures()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        User member = await HomeWithLinesAsync(app.Services, year);
        User other = await UserApiTestData.ProvisionUserAsync(
            app.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"other-{Guid.NewGuid():N}@menlo.app",
            displayName: "Other Payer");
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Rates").Id;
            ProposalDto proposal = (await proposals.CreateAsync(year, new CreateProposalRequest("Other pays rates"), cancellation)).Value;
            (await proposals.StageAsync(
                year,
                proposal.Id,
                new StageProposalChangeRequest(ProposalChangeKind.PayersChange, rates, 4, 0m, Payers: [new PayerDto(other.Id.Value, 100)]),
                cancellation)).IsSuccess.ShouldBeTrue();
        }

        ILocator table = page.GetByTestId("budget-month-table");
        ILocator ratesRow = page.GetByTestId("budget-month-line").Filter(new() { Has = page.GetByTestId("budget-month-name").GetByText("Rates", new() { Exact = true }) });

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-on-button").ClickAsync();
        await Expect(page.GetByTestId("budget-preview-banner")).ToContainTextAsync("Previewing Other pays rates");

        await ChooseViewAsync(member, "Budget Browser Member");
        await OpenAprilAsync();
        await ItShouldTakeTheShareAwayFromTheFirstPayerWithTheStoredShareStruckThrough();

        await page.GotoAsync($"/budgets?year={year}&view={other.Id.Value}&month=4&open=all");
        await ItShouldGiveTheShareToTheSecondPayerWithTheStoredShareStruckThrough();

        await page.GetByTestId("budget-month-link").Nth(3).ClickAsync();
        await Expect(table).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("budget-grid")).ToBeVisibleAsync();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        // Members of other browser tests share the database and the display name, so a member is chosen by id
        async Task ChooseViewAsync(User who, string name)
        {
            await page.GetByTestId("budget-view-button").ClickAsync();
            await page.Locator($"[data-testid=budget-view-choice][href*='view={who.Id.Value}']").ClickAsync();
            await Expect(page.GetByTestId("budget-view-current")).ToHaveTextAsync(name);
        }

        async Task OpenAprilAsync()
        {
            await page.GetByTestId("budget-month-link").Nth(3).ClickAsync();
            await Expect(table).ToBeVisibleAsync();
        }

        async Task ItShouldTakeTheShareAwayFromTheFirstPayerWithTheStoredShareStruckThrough()
        {
            await Expect(table).ToBeVisibleAsync();
            await Expect(ratesRow.GetByTestId("budget-month-planned-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(ratesRow.GetByTestId("budget-month-planned")).ToContainTextAsync("0.00");
        }

        async Task ItShouldGiveTheShareToTheSecondPayerWithTheStoredShareStruckThrough()
        {
            await Expect(table).ToBeVisibleAsync();
            await Expect(ratesRow.GetByTestId("budget-month-planned-was")).ToContainTextAsync("0.00");
            await Expect(ratesRow.GetByTestId("budget-month-planned")).ToContainTextAsync("1\u00a0800.00");
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberTakesAChangeOutOfAProposalAndCommitsIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Rates").Id;
            ProposalDto proposal = (await proposals.CreateAsync(year, new CreateProposalRequest("New school"), cancellation)).Value;
            foreach ((int month, decimal amount) in new[] { (4, 2000m), (8, 2500m) })
            {
                (await proposals.StageAsync(year, proposal.Id, new StageProposalChangeRequest(ProposalChangeKind.DatedChange, rates, month, amount), cancellation))
                    .IsSuccess.ShouldBeTrue();
            }
        }

        string? confirmation = null;
        page.Dialog += (_, dialog) =>
        {
            confirmation = dialog.Message;
            _ = dialog.AcceptAsync();
        };
        ILocator changes = page.GetByTestId("budget-proposal-change");
        ILocator rates2 = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await Expect(changes).ToHaveCountAsync(2);
        await Expect(changes.First.GetByTestId("budget-proposal-change-text")).ToContainTextAsync("Rates");

        await changes.First.GetByTestId("budget-proposal-take-out").ClickAsync();
        await ItShouldHaveTakenOutOnlyTheFirstChange();

        await page.GetByTestId("budget-proposal-commit").ClickAsync();
        await ItShouldAskBeforeCommittingAndPutTheChangeInThePlan();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldHaveTakenOutOnlyTheFirstChange()
        {
            await Expect(changes).ToHaveCountAsync(1);
            await Expect(changes.First.GetByTestId("budget-proposal-change-text")).ToContainTextAsync("August");
            await Expect(page.GetByTestId("budget-proposal-changes")).ToHaveTextAsync("1 change");
        }

        async Task ItShouldAskBeforeCommittingAndPutTheChangeInThePlan()
        {
            await Expect(page.GetByTestId("budget-proposal")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-proposals-empty")).ToBeVisibleAsync();
            confirmation.ShouldNotBeNull().ShouldContain("New school");
            await Expect(rates2.Nth(6)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates2.Nth(7)).ToHaveTextAsync(Planned("2\u00a0500.00"));
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberSwitchesProposalsOnAndOffAndABlockedOneSaysWhy()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Rates").Id;

            async Task StageAsync(string name, int month, decimal amount)
            {
                ProposalDto proposal = (await proposals.CreateAsync(year, new CreateProposalRequest(name), cancellation)).Value;
                (await proposals.StageAsync(year, proposal.Id, new StageProposalChangeRequest(ProposalChangeKind.DatedChange, rates, month, amount), cancellation))
                    .IsSuccess.ShouldBeTrue();
            }

            await StageAsync("Raise rates", 4, 2000m);
            await StageAsync("Lower rates", 6, 1500m);
        }

        ILocator banner = page.GetByTestId("budget-preview-banner");
        ILocator rates2 = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator nets = page.GetByTestId("budget-month").GetByTestId("budget-net");
        // A blocked row names the other proposal too, so find a row by its own name
        ILocator raise = page.GetByTestId("budget-proposal").Filter(new() { Has = page.GetByTestId("budget-proposal-name").GetByText("Raise rates", new() { Exact = true }) });
        ILocator lower = page.GetByTestId("budget-proposal").Filter(new() { Has = page.GetByTestId("budget-proposal-name").GetByText("Lower rates", new() { Exact = true }) });

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await Expect(banner).ToHaveCountAsync(0);

        await raise.GetByTestId("budget-proposal-on-button").ClickAsync();
        await ItShouldPreviewRaiseRates();

        await lower.GetByTestId("budget-proposal-on-button").ClickAsync();
        await ItShouldBlockLowerRatesAndSayWhy();

        await raise.GetByTestId("budget-proposal-off").ClickAsync();
        await ItShouldPreviewLowerRatesNow();

        await banner.GetByTestId("budget-preview-off").ClickAsync();
        await ItShouldShowThePlanAgain();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldPreviewRaiseRates()
        {
            await Expect(banner).ToContainTextAsync("Previewing Raise rates");
            await Expect(raise.GetByTestId("budget-proposal-on")).ToHaveTextAsync("Switched on");
            await Expect(rates2.Nth(3).GetByTestId("budget-line-was")).ToContainTextAsync("1\u00a0800.00");
            await Expect(rates2.Nth(3).GetByTestId("budget-line-now")).ToContainTextAsync("2\u00a0000.00");
            await Expect(nets.Nth(3).GetByTestId("budget-net-was")).ToBeVisibleAsync();
            await Expect(nets.Nth(2).GetByTestId("budget-net-was")).ToHaveCountAsync(0);
        }

        async Task ItShouldBlockLowerRatesAndSayWhy()
        {
            await Expect(lower.GetByTestId("budget-proposal-blocked"))
                .ToContainTextAsync("Blocked: it changes Rates in June to December, as Raise rates does.");
            await Expect(banner.GetByTestId("budget-preview-blocked")).ToContainTextAsync("Lower rates");
            await Expect(rates2.Nth(5).GetByTestId("budget-line-now")).ToContainTextAsync("2\u00a0000.00");
        }

        async Task ItShouldPreviewLowerRatesNow()
        {
            await Expect(banner).ToContainTextAsync("Previewing Lower rates");
            await Expect(lower.GetByTestId("budget-proposal-blocked")).ToHaveCountAsync(0);
            await Expect(rates2.Nth(3).GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(rates2.Nth(5).GetByTestId("budget-line-now")).ToContainTextAsync("1\u00a0500.00");
        }

        async Task ItShouldShowThePlanAgain()
        {
            await Expect(banner).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-line-was")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-net-was")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-proposal-on")).ToHaveCountAsync(0);
            await Expect(rates2.Nth(5)).ToHaveTextAsync(Planned("1\u00a0800.00"));
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberSeesWhichProposalsTheAgentSuggestedAndWhy()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Rates").Id;
            (await proposals.CreateAsync(year, new CreateProposalRequest("Holiday"), cancellation)).IsSuccess.ShouldBeTrue();
            (await proposals.SuggestAsync(
                year,
                new SuggestRequest(rates, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Plan for what Rates costs", "Rates was R2 100 against R1 800 planned."),
                cancellation)).IsSuccess.ShouldBeTrue();
        }

        ILocator suggested = page.GetByTestId("budget-proposal").Filter(new() { HasText = "Plan for what Rates costs" });
        ILocator holiday = page.GetByTestId("budget-proposal").Filter(new() { HasText = "Holiday" });

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");

        await Expect(suggested.GetByTestId("budget-proposal-agent")).ToHaveTextAsync("Suggested by the agent");
        await Expect(suggested.GetByTestId("budget-proposal-trigger")).ToHaveTextAsync("Running over its trend");
        await Expect(suggested.GetByTestId("budget-proposal-reason")).ToHaveTextAsync("Rates was R2 100 against R1 800 planned.");
        await Expect(holiday.GetByTestId("budget-proposal-agent")).ToHaveCountAsync(0);
        await Expect(holiday.GetByTestId("budget-proposal-reason")).ToHaveCountAsync(0);
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    [Arguments(1280)]
    [Arguments(390)]
    public async Task ASuggestionsTextHasTheWidthToReadIt(int width)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await page.SetViewportSizeAsync(width, 900);
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Rates").Id;
            (await proposals.SuggestAsync(
                year,
                new SuggestRequest(rates, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Plan for what Rates costs", "Rates was R2 100 against R1 800 planned."),
                cancellation)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");

        ILocator row = page.GetByTestId("budget-proposal");
        await Expect(row.GetByTestId("budget-proposal-reason")).ToBeVisibleAsync();
        double share = await row.EvaluateAsync<double>(
            "row => row.querySelector('.budget-proposals__text').getBoundingClientRect().width / row.getBoundingClientRect().width");
        bool scrollsSideways = await row.EvaluateAsync<bool>("row => row.scrollWidth > row.clientWidth");

        share.ShouldBeGreaterThan(0.6);
        scrollsSideways.ShouldBeFalse();
    }

    [Test]
    public async Task AMemberChecksNowAndSeesTheSuggestionCountOnTheNavigationAndTheOfflineNotice()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(
            BudgetOn,
            MidMarch(year),
            services =>
            {
                services.RemoveAll<IModelProbe>();
                services.AddSingleton<IModelProbe>(new OfflineModel());
            }));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.SelectMany(c => c.Lines).Single(l => l.Name == "Rates").Id;
            (await proposals.SuggestAsync(
                year,
                new SuggestRequest(rates, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Plan for what Rates costs", "Rates was R2 100 against R1 800 planned."),
                cancellation)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");

        await Expect(page.GetByTestId("mnl-nav").GetByTestId("agent-suggestion-count")).ToHaveTextAsync("1");
        await Expect(page.GetByTestId("budget-agent-offline")).ToContainTextAsync("model is offline");

        await page.GetByTestId("budget-agent-check").ClickAsync();
        await app.HtmxIdleAsync();

        await Expect(page.GetByTestId("budget-agent-last-run")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("budget-agent-check")).ToBeVisibleAsync();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    private sealed class OfflineModel : IModelProbe
    {
        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(false);
    }

    [Test]
    public async Task AMemberRenamesAndRemovesACategory()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        ILocator rows = page.GetByTestId("budget-category-row");
        ILocator panel = page.GetByTestId("budget-category-panel");

        await page.GotoAsync("/budgets");
        await page.GetByTestId("budget-create").ClickAsync();
        await AddCategory("Home");
        await Expect(rows).ToHaveCountAsync(1);
        await page.GetByTestId("budget-rail-close").ClickAsync();
        await rows.First.GetByTestId("budget-category-edit").ClickAsync();
        await page.GetByTestId("budget-category-add-child").ClickAsync();
        await Expect(page.GetByTestId("category-parent").Locator("option:checked")).ToHaveTextAsync("Home");
        await AddCategory("Water");
        await Expect(rows).ToHaveCountAsync(2);

        await rows.Nth(1).GetByTestId("budget-category-edit").ClickAsync();
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-category-menu").ClickAsync();
        await ItShouldOpenThePanelForWater();

        await panel.GetByTestId("edit-category-name").FillAsync(" ");
        await panel.GetByTestId("category-save").ClickAsync();
        await ItShouldRefuseABlankNameInThePanel();

        await panel.GetByTestId("edit-category-name").FillAsync("Municipal water");
        await panel.GetByTestId("category-save").ClickAsync();
        await ItShouldCloseThePanelAndShowTheNewName();

        await rows.Nth(0).GetByTestId("budget-category-edit").ClickAsync();
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-category-menu").ClickAsync();
        await panel.GetByTestId("category-remove").ClickAsync();
        await ItShouldRefuseToRemoveACategoryThatIsNotEmpty();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await Expect(panel).ToHaveCountAsync(0);

        await rows.Nth(1).GetByTestId("budget-category-edit").ClickAsync();
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-category-menu").ClickAsync();
        await panel.GetByTestId("category-remove").ClickAsync();
        await ItShouldRemoveTheSubcategory();

        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task AddCategory(string name)
        {
            if (await page.GetByTestId("category-name").CountAsync() == 0)
            {
                await page.GetByTestId("budget-rail-year").ClickAsync();
            }

            await page.GetByTestId("category-name").FillAsync(name);
            await page.GetByTestId("category-add").ClickAsync();
        }

        async Task ItShouldOpenThePanelForWater()
        {
            await Expect(panel).ToBeVisibleAsync();
            await Expect(panel.GetByTestId("budget-category-panel-title")).ToHaveTextAsync("Water");
            await Expect(panel.GetByTestId("edit-category-name")).ToHaveValueAsync("Water");
            await Expect(panel.GetByTestId("edit-category-parent").Locator("option:checked")).ToHaveTextAsync("Home");
        }

        async Task ItShouldRefuseABlankNameInThePanel()
        {
            await Expect(panel.GetByTestId("error-edit-category-name")).ToContainTextAsync("A category needs a name");
            await Expect(panel).ToBeVisibleAsync();
        }

        async Task ItShouldCloseThePanelAndShowTheNewName()
        {
            await Expect(panel).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-category-name")).ToHaveTextAsync(["Home", "Municipal water"]);
            await Expect(page.GetByText("Saved Municipal water.")).ToBeVisibleAsync();
        }

        async Task ItShouldRefuseToRemoveACategoryThatIsNotEmpty()
        {
            await Expect(panel.GetByTestId("budget-category-remove-error")).ToContainTextAsync("isn't empty");
            await Expect(rows).ToHaveCountAsync(2);
        }

        async Task ItShouldRemoveTheSubcategory()
        {
            await Expect(panel).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-category-name")).ToHaveTextAsync(["Home"]);
            await Expect(page.GetByText("Removed Municipal water.")).ToBeVisibleAsync();
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberSeesTheLinesOfACategoryInTheGrid()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator lines = page.GetByTestId("budget-line-row");

        await ItShouldShowEachLineUnderItsCategory();
        await ItShouldShowTheMonthsFromMarchAndTheYear();
        await ItShouldNotLetACellBeEdited();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowEachLineUnderItsCategory()
        {
            await Expect(page.GetByTestId("budget-grid").Locator("tbody tr[data-testid=budget-category-row], tbody tr[data-testid=budget-line-row]")).ToHaveCountAsync(3);
            await Expect(lines.GetByTestId("budget-line-name")).ToHaveTextAsync(["Rates", "Water"]);
        }

        async Task ItShouldShowTheMonthsFromMarchAndTheYear()
        {
            ILocator rates = lines.Nth(0).GetByTestId("budget-line-amount");
            await Expect(rates).ToHaveCountAsync(12);
            await Expect(rates.Nth(1)).ToHaveTextAsync(Planned("0.00"));
            await Expect(rates.Nth(2)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(lines.Nth(0).GetByTestId("budget-line-total")).ToHaveTextAsync("R\u00a018\u00a0000.00");
            await Expect(lines.Nth(1).GetByTestId("budget-line-total")).ToHaveTextAsync("R\u00a06\u00a0500.00");
        }

        async Task ItShouldNotLetACellBeEdited()
        {
            await Expect(lines.Locator("input, select, textarea, button, [contenteditable]")).ToHaveCountAsync(0);
            await lines.Nth(0).GetByTestId("budget-line-amount").Nth(4).DblClickAsync();
            await Expect(lines.Locator("input")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberSetsUpACategoryFromItsForm()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        (Guid home, Guid car) = await TwoCategoriesWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator homeRow = page.GetByTestId("budget-category-row").Nth(0);
        await homeRow.GetByTestId("budget-category-edit").ClickAsync();
        ILocator form = page.GetByTestId("budget-plan-form");
        await ItShouldOpenTheFormUnderTheRowAndKeepItInTheAddress();
        await ItShouldOfferNoMonthBeforeMarch();

        await form.GetByLabel("Rates", new() { Exact = true }).FillAsync("1800");
        await form.GetByTestId("plan-from-month").SelectOptionAsync("4");
        // Changing the month reloads the form: let that finish, so the next step works on the reloaded form
        await app.HtmxIdleAsync();
        await ItShouldKeepWhatWasTypedWhenTheMonthChanges();

        await form.GetByLabel("Water", new() { Exact = true }).FillAsync("650");
        await form.GetByTestId("plan-save").ClickAsync();
        await ItShouldSayItWasSaved();
        await ItShouldShowTheAmountsFromAprilInTheGrid();
        await ItShouldOpenTheNextCategoryNotYetSetUp();

        await form.GetByTestId("plan-cancel").ClickAsync();
        await ItShouldCloseTheForm();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldOpenTheFormUnderTheRowAndKeepItInTheAddress()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&edit={home}$");
            await Expect(page.GetByTestId("budget-grid").Locator("tbody tr[data-level=top], tbody tr[data-level=form]").Nth(1)).ToHaveAttributeAsync("data-level", "form");
            await Expect(form.GetByTestId("budget-plan-form-title")).ToHaveTextAsync("Home");
            await Expect(homeRow.GetByTestId("budget-category-edit")).ToHaveAttributeAsync("aria-expanded", "true");
        }

        async Task ItShouldOfferNoMonthBeforeMarch()
        {
            await Expect(form.GetByTestId("plan-from-month").Locator("option").First).ToHaveTextAsync($"March {year}");
            await Expect(form.GetByTestId("plan-from-month")).ToHaveValueAsync("3");
        }

        async Task ItShouldKeepWhatWasTypedWhenTheMonthChanges()
        {
            await Expect(form.GetByTestId("plan-from-month")).ToHaveValueAsync("4");
            await Expect(form.GetByLabel("Rates", new() { Exact = true })).ToHaveValueAsync("1800");
        }

        async Task ItShouldSayItWasSaved() =>
            await Expect(page.GetByText($"Saved Home from April {year}.")).ToBeVisibleAsync();

        async Task ItShouldShowTheAmountsFromAprilInTheGrid()
        {
            ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
            await Expect(rates.Nth(2)).ToHaveTextAsync(Planned("0.00"));
            await Expect(rates.Nth(3)).ToHaveTextAsync(Planned("1\u00a0800.00"));
        }

        async Task ItShouldOpenTheNextCategoryNotYetSetUp()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&edit={car}$");
            await Expect(form.GetByTestId("budget-plan-form-title")).ToHaveTextAsync("Transport");
        }

        async Task ItShouldCloseTheForm()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}$");
            await Expect(form).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberSetsUpACategoryFromTheChecklist()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        (Guid home, Guid transport) = await TwoCategoriesWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-rail-checklist").ClickAsync();
        ILocator checklist = page.GetByTestId("budget-checklist");
        ILocator items = checklist.GetByTestId("budget-checklist-item");
        await ItShouldCountNoneSetUpAndListBoth();

        await items.Filter(new() { HasText = "Home" }).ClickAsync();
        ILocator form = page.GetByTestId("budget-plan-form");
        await ItShouldOpenTheCategorysFormAndKeepTheChecklistOpen();

        await form.GetByLabel("Water", new() { Exact = true }).FillAsync("650");
        await form.GetByLabel("Rates", new() { Exact = true }).FillAsync("1800");
        await form.GetByTestId("plan-save").ClickAsync();
        await ItShouldShowTheAmountsInTheGrid();
        await ItShouldCountOneSetUpAndOpenTheNext();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldCountNoneSetUpAndListBoth()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&panel=checklist$");
            await Expect(checklist.GetByTestId("budget-checklist-summary")).ToContainTextAsync("0 of 2 set up");
            await Expect(items).ToHaveTextAsync(["Home", "Transport"]);
        }

        async Task ItShouldOpenTheCategorysFormAndKeepTheChecklistOpen()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&panel=checklist&edit={home}$");
            await Expect(form.GetByTestId("budget-plan-form-title")).ToHaveTextAsync("Home");
            await Expect(items.Filter(new() { HasText = "Home" })).ToHaveAttributeAsync("aria-current", "page");
        }

        async Task ItShouldShowTheAmountsInTheGrid() =>
            await Expect(page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount").Nth(2))
                .ToHaveTextAsync(Planned("1\u00a0800.00"));

        async Task ItShouldCountOneSetUpAndOpenTheNext()
        {
            await page.UrlMatchesAsync($"/budgets\\?year={year}&panel=checklist&edit={transport}$");
            await Expect(checklist.GetByTestId("budget-checklist-summary")).ToContainTextAsync("1 of 2 set up");
            await Expect(items).ToHaveTextAsync(["Transport"]);
            await Expect(form.GetByTestId("budget-plan-form-title")).ToHaveTextAsync("Transport");
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberAddsChangesAndRemovesALineFromACategorysForm()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        (Guid home, _) = await TwoCategoriesWithLinesAsync(app.Services, year);
        string tag = $"Child {Guid.NewGuid():N}"[..12];
        ILocator form = page.GetByTestId("budget-plan-form");
        ILocator panel = page.GetByTestId("budget-line-panel");

        await page.GotoAsync($"/budgets?year={year}&edit={home}&open=all");
        await form.GetByTestId("plan-add-line").ClickAsync();
        await ItShouldOpenThePanelToAddALineToHome();

        await panel.GetByTestId("line-name").FillAsync("Electricity");
        await panel.GetByTestId("line-type").SelectOptionAsync("variable");
        await panel.GetByTestId("line-payer").SelectOptionAsync(new SelectOptionValue { Label = "Budget Browser Member" });
        await panel.GetByTestId("line-payer-percent").FillAsync("60");
        await ItShouldCountTheSharesAsTheyAreTyped();
        await panel.GetByTestId("line-save").ClickAsync();
        await ItShouldRefuseSharesThatDontAddTo100();

        await panel.GetByTestId("line-payer-percent").FillAsync("100");
        await panel.GetByTestId("line-beneficiary").SelectOptionAsync("new");
        await panel.GetByTestId("line-new-tag").FillAsync(tag);
        await panel.GetByTestId("line-can-be-cut").CheckAsync();
        await panel.GetByTestId("line-save").ClickAsync();
        await ItShouldAddTheLineAndKeepTheFormOpen();

        await form.GetByRole(AriaRole.Button, new() { Name = "Change or remove Electricity" }).ClickAsync();
        await ItShouldShowTheLineAsItWasSaved();
        await panel.GetByTestId("line-name").FillAsync("Power");
        await panel.GetByTestId("line-save").ClickAsync();
        await ItShouldRenameTheLine();

        await form.GetByRole(AriaRole.Button, new() { Name = "Change or remove Power" }).ClickAsync();
        await panel.GetByTestId("line-remove").ClickAsync();
        await ItShouldRemoveTheLine();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldOpenThePanelToAddALineToHome()
        {
            await Expect(panel).ToBeVisibleAsync();
            await Expect(panel.GetByTestId("budget-line-panel-title")).ToHaveTextAsync("Add a line to Home");
            await Expect(panel.GetByTestId("line-direction")).ToHaveValueAsync("expense");
        }

        async Task ItShouldCountTheSharesAsTheyAreTyped() =>
            await Expect(panel.GetByTestId("line-payers-total")).ToHaveTextAsync("60%");

        async Task ItShouldRefuseSharesThatDontAddTo100()
        {
            await Expect(panel.GetByTestId("error-line-payer")).ToContainTextAsync("They must add to 100%");
            await Expect(panel.GetByTestId("line-name")).ToHaveValueAsync("Electricity");
        }

        async Task ItShouldAddTheLineAndKeepTheFormOpen()
        {
            await Expect(panel).ToHaveCountAsync(0);
            await Expect(page.GetByText("Added Electricity.")).ToBeVisibleAsync();
            await page.UrlMatchesAsync($"/budgets\\?year={year}&edit={home}$");
            await Expect(page.GetByTestId("budget-line-name")).ToContainTextAsync(["Electricity", "Rates", "Water", "Car"]);
            await Expect(form.GetByLabel("Electricity", new() { Exact = true })).ToBeVisibleAsync();
        }

        async Task ItShouldShowTheLineAsItWasSaved()
        {
            await Expect(panel.GetByTestId("budget-line-panel-title")).ToHaveTextAsync("Electricity");
            await Expect(panel.GetByTestId("line-type")).ToHaveValueAsync("variable");
            await Expect(panel.GetByTestId("line-payer-percent")).ToHaveValueAsync("100");
            await Expect(panel.GetByTestId("line-beneficiary").Locator("option:checked")).ToHaveTextAsync(tag);
            await Expect(panel.GetByTestId("line-can-be-cut")).ToBeCheckedAsync();
        }

        async Task ItShouldRenameTheLine()
        {
            await Expect(panel).ToHaveCountAsync(0);
            await Expect(page.GetByText("Saved Power.")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-line-name")).ToContainTextAsync(["Power", "Rates", "Water", "Car"]);
        }

        async Task ItShouldRemoveTheLine()
        {
            await Expect(panel).ToHaveCountAsync(0);
            await Expect(page.GetByText("Removed Power.")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-line-name")).ToHaveTextAsync(["Rates", "Water", "Car"]);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // A budget with Home (Rates and Water) and Transport (Car), none of them planned yet
    private static async Task<(Guid Home, Guid Transport)> TwoCategoriesWithLinesAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Browser Member");

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        Guid transport = (await budgets.AddCategoryAsync(year, "Transport", null, cancellation)).Value.Id;

        async Task AddLineAsync(Guid category, string name) =>
            (await lines.AddLineAsync(
                year,
                new AddLineRequest(category, name, LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                cancellation)).IsSuccess.ShouldBeTrue();

        await AddLineAsync(home, "Water");
        await AddLineAsync(home, "Rates");
        await AddLineAsync(transport, "Car");
        return (home, transport);
    }

    [Test]
    public async Task AMemberFoldsAndOpensACategoryAndSeesLayerChipsApartFromTheAmount()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid ratesId = (await plan.GetAsync(year, TestContext.Current!.Execution.CancellationToken))!
                .Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            (await plan.OverrideAsync(year, ratesId, 5, new OverrideRequest(2500m), TestContext.Current.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        ILocator home = page.GetByTestId("budget-category-row").Filter(new() { HasText = "Home" });
        ILocator toggle = home.GetByTestId("budget-category-toggle");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" });

        await page.GotoAsync($"/budgets?year={year}");
        await ItShouldStartFolded();

        await toggle.ClickAsync();
        await app.HtmxIdleAsync();
        await ItShouldShowTheLinesWithTheirTypeTagOnceOpened();
        await ItShouldKeepTheCategoryOpenAfterAReload();
        await ItShouldShowTheLayerChipsApartFromTheAmount();

        await toggle.ClickAsync();
        await app.HtmxIdleAsync();
        await ItShouldStartFolded();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task ItShouldStartFolded()
        {
            await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
            await Expect(page.GetByTestId("budget-line-row")).ToHaveCountAsync(0);
            await Expect(home.GetByTestId("budget-category-edit")).ToHaveCountAsync(1);
            await Expect(home.GetByTestId("budget-category-menu")).ToHaveCountAsync(0);
            await Expect(home.GetByTestId("budget-category-add-child")).ToHaveCountAsync(0);
        }

        async Task ItShouldShowTheLinesWithTheirTypeTagOnceOpened()
        {
            await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(page.GetByTestId("budget-line-name")).ToHaveTextAsync(["Rates", "Water"]);
            await Expect(rates.GetByTestId("budget-line-type")).ToHaveTextAsync("Fixed");
        }

        async Task ItShouldKeepTheCategoryOpenAfterAReload()
        {
            await page.ReloadAsync();
            await Expect(page.GetByTestId("budget-line-row")).ToHaveCountAsync(2);
        }

        async Task ItShouldShowTheLayerChipsApartFromTheAmount()
        {
            ILocator may = rates.GetByTestId("budget-line-amount").Nth(4);
            ILocator chips = may.GetByTestId("budget-line-layer");
            await Expect(chips).ToHaveTextAsync(["B", "O"]);
            double amountBottom = (await may.GetByTestId("budget-line-override").BoundingBoxAsync())!.Y
                + (await may.GetByTestId("budget-line-override").BoundingBoxAsync())!.Height;
            ((double)(await chips.First.BoundingBoxAsync())!.Y).ShouldBeGreaterThanOrEqualTo(amountBottom - 1);
        }
    }

    // A budget with a Home category holding two lines, committed from March: Rates at R1 800 and Water at R650
    private static async Task<User> HomeWithLinesAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Browser Member");

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Result<CategoryDto, BudgetError> home = await budgets.AddCategoryAsync(year, "Home", null, cancellation);

        async Task<Guid> AddLineAsync(string name)
        {
            Result<LineDto, BudgetError> added = await lines.AddLineAsync(
                year,
                new AddLineRequest(home.Value.Id, name, LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                cancellation);
            return added.Value.Id;
        }

        Guid water = await AddLineAsync("Water");
        Guid rates = await AddLineAsync("Rates");
        (await plan.CommitAsync(year, new CommitRequest(3, [new LineAmountDto(rates, 1800m), new LineAmountDto(water, 650m)]), cancellation))
            .IsSuccess.ShouldBeTrue();
        return member;
    }

    [Test]
    public async Task AMemberOverridesOneMonthAndTheOverrideSurvivesABaselineChange()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        ILocator form = page.GetByTestId("budget-plan-form");

        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-one-month").ClickAsync();
        await panel.GetByTestId("adjust-one-month").SelectOptionAsync("5");
        await panel.GetByTestId("adjust-amount").FillAsync("2500");
        await panel.GetByTestId("adjust-save").ClickAsync();
        await ItShouldMarkMayWithTheCalculatedAmountBeneath("1\u00a0800.00");

        await form.GetByLabel("Rates", new() { Exact = true }).FillAsync("2000");
        await form.GetByTestId("plan-from-month").SelectOptionAsync("4");
        // Changing the month reloads the form: let that finish, so the next step works on the reloaded form
        await app.HtmxIdleAsync();
        await Expect(form.GetByTestId("plan-from-month")).ToHaveValueAsync("4");
        await Expect(form.GetByLabel("Rates", new() { Exact = true })).ToHaveValueAsync("2000");
        await form.GetByTestId("plan-save").ClickAsync();
        await ItShouldKeepTheOverrideAndMoveTheCalculatedAmount();

        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-one-month").ClickAsync();
        await ItShouldListTheOverrideWithItsCalculatedAmount();
        await panel.GetByTestId("adjust-override-remove").ClickAsync();
        await ItShouldRestoreTheCalculatedAmountAndRemoveTheMarker();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task OpenRatesAdjust()
        {
            if (await form.CountAsync() == 0)
            {
                await page.GetByTestId("budget-category-edit").First.ClickAsync();
            }

            await form.GetByTestId("plan-line-adjust").First.ClickAsync();
            await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Rates");
        }

        async Task ItShouldMarkMayWithTheCalculatedAmountBeneath(string calculated)
        {
            await Expect(page.GetByText($"Saved Rates for May {year} only.")).ToBeVisibleAsync();
            await Expect(rates.Nth(4)).ToHaveAttributeAsync("data-overridden", "true");
            await Expect(rates.Nth(4).GetByTestId("budget-line-override")).ToContainTextAsync("2\u00a0500.00");
            await Expect(rates.Nth(4).GetByTestId("budget-line-calculated")).ToContainTextAsync(calculated);
            await Expect(rates.Nth(3)).Not.ToHaveAttributeAsync("data-overridden", "true");
        }

        async Task ItShouldKeepTheOverrideAndMoveTheCalculatedAmount()
        {
            await Expect(page.GetByText($"Saved Home from April {year}.")).ToBeVisibleAsync();
            await Expect(rates.Nth(3)).ToHaveTextAsync(Planned("2\u00a0000.00"));
            await Expect(rates.Nth(4).GetByTestId("budget-line-override")).ToContainTextAsync("2\u00a0500.00");
            await Expect(rates.Nth(4).GetByTestId("budget-line-calculated")).ToContainTextAsync("2\u00a0000.00");
        }

        async Task ItShouldListTheOverrideWithItsCalculatedAmount()
        {
            await Expect(panel.GetByTestId("adjust-override")).ToHaveCountAsync(1);
            await Expect(panel.GetByTestId("adjust-override-month")).ToHaveTextAsync($"May {year}");
            await Expect(panel.GetByTestId("adjust-override-calculated")).ToContainTextAsync("2\u00a0000.00");
        }

        async Task ItShouldRestoreTheCalculatedAmountAndRemoveTheMarker()
        {
            await Expect(page.GetByText($"Removed the override on Rates for May {year}.")).ToBeVisibleAsync();
            await Expect(rates.Nth(4)).ToHaveTextAsync(Planned("2\u00a0000.00"));
            await Expect(rates.Nth(4)).Not.ToHaveAttributeAsync("data-overridden", "true");
            await Expect(page.GetByTestId("budget-line-calculated")).ToHaveCountAsync(0);
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberChangesWhoPaysForALineFromAMonth()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        await UserApiTestData.ProvisionUserAsync(
            app.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Second Payer");

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        ILocator form = page.GetByTestId("budget-plan-form");

        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await form.GetByTestId("plan-line-adjust").First.ClickAsync();
        await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Rates");
        await panel.GetByTestId("adjust-action-payers").ClickAsync();
        await Expect(panel.GetByTestId("adjust-payer-row")).ToHaveCountAsync(1);
        await panel.GetByTestId("adjust-payers-month").SelectOptionAsync("5");
        await panel.GetByTestId("adjust-payer-percent").FillAsync("60");
        await panel.GetByTestId("adjust-payer-add").ClickAsync();
        await panel.GetByTestId("adjust-payer").Last.SelectOptionAsync(new SelectOptionValue { Label = "Second Payer" });
        await panel.GetByTestId("adjust-payer-percent").Last.FillAsync("40");
        await Expect(panel.GetByTestId("adjust-payers-total")).ToHaveTextAsync("100%");
        await panel.GetByTestId("adjust-save").ClickAsync();

        await Expect(page.GetByText($"Saved who pays for Rates from May {year}.")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("budget-adjust-panel")).ToHaveCountAsync(0);

        using (IServiceScope scope = app.Services.CreateScope())
        {
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, TestContext.Current!.Execution.CancellationToken))!
                .Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            LineDto line = (await scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>().GetLineAsync(year, rates, TestContext.Current!.Execution.CancellationToken))!;
            LinePayersDto change = line.PayerChanges!.Single();
            change.FromMonth.ShouldBe(5);
            change.Payers.Select(p => p.Percent).Order().ShouldBe([40, 60]);
        }

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberSetsWhoPaysOnceSomethingHappensAndEachPayersViewFollowsTheTrigger()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        User first = await HomeWithLinesAsync(app.Services, year);
        User second = await UserApiTestData.ProvisionUserAsync(
            app.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Second Payer");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await panel.GetByTestId("adjust-action-triggered-payers").ClickAsync();
        await panel.GetByTestId("adjust-triggered-payers-new-name").FillAsync("New job");
        await panel.GetByTestId("adjust-triggered-payers-new-month").SelectOptionAsync("6");
        await panel.GetByTestId("adjust-payer-percent").FillAsync("60");
        await panel.GetByTestId("adjust-payer-add").ClickAsync();
        await panel.GetByTestId("adjust-payer").Last.SelectOptionAsync(new SelectOptionValue { Value = second.Id.Value.ToString() });
        await panel.GetByTestId("adjust-payer-percent").Last.FillAsync("40");
        await Expect(panel.GetByTestId("adjust-payers-total")).ToHaveTextAsync("100%");
        await panel.GetByTestId("adjust-save").ClickAsync();
        await Expect(page.GetByText("Saved who pays for Rates once New job happens.")).ToBeVisibleAsync();
        await ItShouldSplitRatesFrom(6);

        await page.GotoAsync($"/budgets?year={year}&panel=triggers&open=all");
        await page.GetByTestId("budget-trigger-edit").ClickAsync();
        await page.GetByTestId("budget-trigger-edit-month").SelectOptionAsync("8");
        await page.GetByTestId("budget-trigger-edit-save").ClickAsync();
        await Expect(page.GetByText("Saved New job.")).ToBeVisibleAsync();
        await ItShouldSplitRatesFrom(8);

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        // Rates is R1 800 a month: all the first member's before the month, then split 60 to 40
        async Task ItShouldSplitRatesFrom(int month)
        {
            await page.GotoAsync($"/budgets?year={year}&view={first.Id.Value}&open=all");
            await Expect(rates.Nth(month - 2)).ToContainTextAsync("1\u00a0800.00");
            await Expect(rates.Nth(month - 1)).ToContainTextAsync("1\u00a0080.00");
            await page.GotoAsync($"/budgets?year={year}&view={second.Id.Value}&open=all");
            await Expect(rates.Nth(month - 2)).Not.ToContainTextAsync("720.00");
            await Expect(rates.Nth(month - 1)).ToContainTextAsync("720.00");
        }
    }

    [Test]
    [Arguments(390, 844, ColorScheme.Dark)]
    [Arguments(1280, 900, ColorScheme.Light)]
    public async Task TheTriggeredPayersFormFitsItsPanelAndKeepsItsStyles(int width, int height, ColorScheme scheme)
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = width, Height = height },
            colorScheme: scheme);
        IPage page = app.Page;
        User member = await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            TriggerDto job = (await scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>()
                .AddAsync(year, new AddTriggerRequest("A new job with a rather long name that could crowd the row", 6), cancellation)).Value;
            (await plan.AddTriggeredPayersAsync(year, rates, new TriggeredPayersRequest(job.Id, [new PayerDto(member.Id.Value, 100)]), cancellation)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await panel.GetByTestId("adjust-action-triggered-payers").ClickAsync();

        await ItShouldBeAStyledChangeList(panel.GetByTestId("adjust-triggered-payers-changes"));
        await Expect(panel.GetByTestId("adjust-payer-row")).ToHaveCSSAsync("display", "grid");
        await Expect(panel.GetByTestId("adjust-save")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        (await panel.GetByTestId("adjust-triggered-payers-trigger").EvaluateAsync<bool>("e => e.scrollWidth <= e.parentElement.clientWidth")).ShouldBeTrue();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberGivesAnEventLineAnAmountInOneMonthAndRemovesIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
            Guid categoryId = (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>().GetAsync(year, TestContext.Current!.Execution.CancellationToken))!
                .Categories.Single().Id;
            User member = await UserApiTestData.ProvisionUserAsync(
                app.Services,
                externalId: $"external-{Guid.NewGuid():N}",
                email: $"member-{Guid.NewGuid():N}@menlo.app",
                displayName: "Event Member");
            (await lines.AddLineAsync(
                year,
                new AddLineRequest(categoryId, "Holiday", LineDirection.Expense, LineType.Event, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                TestContext.Current.Execution.CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator holiday = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Holiday" }).GetByTestId("budget-line-amount");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        ILocator form = page.GetByTestId("budget-plan-form");

        await OpenHolidayAdjust();
        await Expect(panel.GetByTestId("adjust-action-from-month")).ToHaveCountAsync(0);
        await panel.GetByTestId("adjust-action-event-amounts").ClickAsync();
        await Expect(panel.GetByTestId("adjust-event-amounts-empty")).ToBeVisibleAsync();
        await panel.GetByTestId("adjust-event-month").SelectOptionAsync("6");
        await panel.GetByTestId("adjust-amount").FillAsync("4000");
        await panel.GetByTestId("adjust-save").ClickAsync();
        await Expect(page.GetByText($"Saved Holiday for June {year}.")).ToBeVisibleAsync();
        await Expect(holiday.Nth(5)).ToContainTextAsync("4\u00a0000.00");
        await Expect(holiday.Nth(5).GetByTestId("budget-line-layers")).ToHaveTextAsync("E");
        await Expect(holiday.Nth(4)).ToHaveTextAsync(Planned("0.00"));
        await Expect(holiday.Nth(4).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);

        await OpenHolidayAdjust();
        await panel.GetByTestId("adjust-action-event-amounts").ClickAsync();
        await Expect(panel.GetByTestId("adjust-event-amount-month")).ToHaveTextAsync($"June {year}");
        await panel.GetByTestId("adjust-event-amount-remove").ClickAsync();
        await Expect(page.GetByText($"Removed the event amount on Holiday for June {year}.")).ToBeVisibleAsync();
        await Expect(holiday.Nth(5)).ToHaveTextAsync(Planned("0.00"));
        await Expect(holiday.Nth(5).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task OpenHolidayAdjust()
        {
            if (await form.CountAsync() == 0)
            {
                await page.GetByTestId("budget-category-edit").First.ClickAsync();
            }

            await form.GetByTestId("plan-line-adjust").First.ClickAsync(); // lines are in name order: Holiday, Rates, Water
            await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Holiday");
        }
    }

    [Test]
    public async Task AMemberAddsAYearlyChangeSeesItsLetterAndRemovesIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator panel = page.GetByTestId("budget-adjust-panel");

        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-yearly").ClickAsync();
        await ItShouldRefuseAPercentageBelowMinusOneHundredAndKeepTheForm();
        await panel.GetByTestId("adjust-yearly-from").SelectOptionAsync("5");
        await panel.GetByTestId("adjust-yearly-value").FillAsync("10");
        await panel.GetByTestId("adjust-save").ClickAsync();
        await ItShouldRaiseMayOnwardsWithTheYLetter();

        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-yearly").ClickAsync();
        await Expect(panel.GetByTestId("adjust-yearly-change-rate")).ToHaveTextAsync("+10%");
        await panel.GetByTestId("adjust-yearly-change-remove").ClickAsync();
        await ItShouldRestoreTheBaselineAndRemoveTheLetter();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task OpenRatesAdjust()
        {
            if (await page.GetByTestId("budget-plan-form").CountAsync() == 0)
            {
                await page.GetByTestId("budget-category-edit").First.ClickAsync();
            }

            await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
            await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Rates");
        }

        async Task ItShouldRefuseAPercentageBelowMinusOneHundredAndKeepTheForm()
        {
            await panel.GetByTestId("adjust-yearly-value").FillAsync("-150");
            await panel.GetByTestId("adjust-save").ClickAsync();
            await Expect(panel.GetByTestId("budget-adjust-yearly-form")).ToContainTextAsync("A percentage can't be below -100");
            await Expect(panel.GetByTestId("adjust-yearly-value")).ToHaveValueAsync("-150");
            await Expect(panel.GetByTestId("adjust-yearly-value")).ToHaveAttributeAsync("aria-invalid", "true");
            await Expect(rates.Nth(4).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }

        async Task ItShouldRaiseMayOnwardsWithTheYLetter()
        {
            await Expect(page.GetByText($"Saved a yearly change on Rates from May {year}.")).ToBeVisibleAsync();
            await Expect(rates.Nth(3)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates.Nth(3).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
            await Expect(rates.Nth(4)).ToContainTextAsync("1\u00a0980.00");
            await Expect(rates.Nth(4).GetByTestId("budget-line-layers")).ToHaveTextAsync("BY");
            await Expect(rates.Nth(11)).ToContainTextAsync("1\u00a0980.00");
        }

        async Task ItShouldRestoreTheBaselineAndRemoveTheLetter()
        {
            await Expect(page.GetByText("Removed the yearly change on Rates.")).ToBeVisibleAsync();
            await Expect(rates.Nth(4)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(page.GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }
    }

    [Test]
    public async Task TheYearlyChangeFormIsLegibleOnAPhoneInTheDarkTheme()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, TestContext.Current!.Execution.CancellationToken))!
                .Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            (await plan.AddYearlyChangeAsync(year, rates, new YearlyChangeRequest(5, 10m, null), TestContext.Current.Execution.CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await panel.GetByTestId("adjust-action-yearly").ClickAsync();

        await Expect(panel.GetByTestId("adjust-yearly-change")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-yearly-change-remove")).ToBeVisibleAsync();
        await ItShouldBeAStyledChangeList(panel.GetByTestId("adjust-yearly-changes"));
        await Expect(panel.GetByTestId("adjust-yearly-value")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-save")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberAddsASeasonalVariationSeesItsLetterInItsMonthsOnlyAndRemovesIt()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator panel = page.GetByTestId("budget-adjust-panel");

        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-seasonal").ClickAsync();
        await ItShouldRefuseNoMonthsAndKeepTheValue();
        await panel.GetByLabel("June", new() { Exact = true }).CheckAsync();
        await panel.GetByLabel("July", new() { Exact = true }).CheckAsync();
        await panel.GetByLabel("August", new() { Exact = true }).CheckAsync();
        await panel.GetByTestId("adjust-save").ClickAsync();
        await ItShouldRaiseOnlyJuneToAugustWithTheSLetter();

        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-seasonal").ClickAsync();
        await Expect(panel.GetByTestId("adjust-seasonal-variation-rate")).ToHaveTextAsync("+25%");
        await Expect(panel.GetByTestId("adjust-seasonal-variation-months")).ToHaveTextAsync("in June, July and August");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Remove the seasonal variation in June, July and August" }).ClickAsync();
        await ItShouldRestoreTheBaselineAndRemoveTheLetter();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task OpenRatesAdjust()
        {
            if (await page.GetByTestId("budget-plan-form").CountAsync() == 0)
            {
                await page.GetByTestId("budget-category-edit").First.ClickAsync();
            }

            await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
            await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Rates");
        }

        async Task ItShouldRefuseNoMonthsAndKeepTheValue()
        {
            await panel.GetByTestId("adjust-seasonal-value").FillAsync("25");
            await panel.GetByTestId("adjust-save").ClickAsync();
            await Expect(panel.GetByTestId("error-adjust-seasonal-months")).ToHaveTextAsync("Choose at least one month.");
            await Expect(panel.GetByTestId("adjust-seasonal-value")).ToHaveValueAsync("25");
            await Expect(rates.Nth(5).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }

        async Task ItShouldRaiseOnlyJuneToAugustWithTheSLetter()
        {
            await Expect(page.GetByText("Saved a seasonal variation on Rates in June, July and August.")).ToBeVisibleAsync();
            await Expect(rates.Nth(4)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates.Nth(4).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
            await Expect(rates.Nth(5)).ToContainTextAsync("2\u00a0250.00");
            await Expect(rates.Nth(5).GetByTestId("budget-line-layers")).ToHaveTextAsync("BS");
            await Expect(rates.Nth(7).GetByTestId("budget-line-layers")).ToHaveTextAsync("BS");
            await Expect(rates.Nth(8)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates.Nth(8).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }

        async Task ItShouldRestoreTheBaselineAndRemoveTheLetter()
        {
            await Expect(page.GetByText("Removed the seasonal variation on Rates.")).ToBeVisibleAsync();
            await Expect(rates.Nth(5)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(page.GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }
    }

    [Test]
    public async Task TheSeasonalVariationFormIsLegibleOnAPhoneInTheDarkTheme()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, TestContext.Current!.Execution.CancellationToken))!
                .Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            (await plan.AddSeasonalVariationAsync(year, rates, new SeasonalVariationRequest([6, 7, 8, 9], 25m, null), TestContext.Current.Execution.CancellationToken))
                .IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await panel.GetByTestId("adjust-action-seasonal").ClickAsync();

        await Expect(panel.GetByTestId("adjust-seasonal-variation")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-seasonal-variation-remove")).ToBeVisibleAsync();
        await ItShouldBeAStyledChangeList(panel.GetByTestId("adjust-seasonal-variations"));
        await Expect(panel.GetByTestId("adjust-seasonal-month")).ToHaveCountAsync(12);
        await Expect(panel.GetByLabel("September", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(panel.GetByLabel("December", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-seasonal-value")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-save")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        (await panel.GetByTestId("adjust-seasonal-months").EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth")).ShouldBeTrue();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // An Adjust list of a line's changes: no bullets or indent, each row a flex row with its remove button at the end and a
    // line beneath it. Scoped CSS only reaches its own component, so a list whose rules live elsewhere fails this
    private static async Task ItShouldBeAStyledChangeList(ILocator list)
    {
        (await list.EvaluateAsync<string>("e => getComputedStyle(e).listStyleType")).ShouldBe("none");
        (await list.EvaluateAsync<string>("e => getComputedStyle(e).paddingLeft")).ShouldBe("0px");
        (await list.EvaluateAsync<string>("e => getComputedStyle(e).display")).ShouldBe("flex");
        ILocator item = list.Locator("li").First;
        (await item.EvaluateAsync<string>("e => getComputedStyle(e).display")).ShouldBe("flex");
        (await item.EvaluateAsync<string>("e => getComputedStyle(e).borderBottomStyle")).ShouldBe("solid");
        (await item.EvaluateAsync<bool>(
            "e => { const b = e.querySelector('button').getBoundingClientRect(); return Math.abs(e.getBoundingClientRect().right - b.right) < 1; }"))
            .ShouldBeTrue("the remove button sits at the end of its row");
    }

    [Test]
    public async Task TheEventAmountsListIsStyledOnAPhoneInTheDarkTheme()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid categoryId = (await plan.GetAsync(year, cancellation))!.Categories.Single().Id;
            User member = await UserApiTestData.ProvisionUserAsync(
                app.Services,
                externalId: $"external-{Guid.NewGuid():N}",
                email: $"member-{Guid.NewGuid():N}@menlo.app",
                displayName: "Event Member");
            Result<LineDto, BudgetError> holiday = await scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>().AddLineAsync(
                year,
                new AddLineRequest(categoryId, "Holiday", LineDirection.Expense, LineType.Event, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                cancellation);
            (await plan.SetEventAmountAsync(year, holiday.Value.Id, 6, new EventAmountRequest(4000m), cancellation)).IsSuccess.ShouldBeTrue();
            (await plan.SetEventAmountAsync(year, holiday.Value.Id, 12, new EventAmountRequest(12500.5m), cancellation)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync(); // Holiday comes first by name
        await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Holiday");
        await panel.GetByTestId("adjust-action-event-amounts").ClickAsync();

        await Expect(panel.GetByTestId("adjust-event-amount")).ToHaveCountAsync(2);
        await ItShouldBeAStyledChangeList(panel.GetByTestId("adjust-event-amounts"));
        await Expect(panel.GetByTestId("adjust-event-amount-remove").Last).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AnOverriddenMonthIsLegibleOnAPhoneInTheDarkTheme()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, TestContext.Current!.Execution.CancellationToken))!
                .Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            (await plan.OverrideAsync(year, rates, 5, new OverrideRequest(2500m), TestContext.Current.Execution.CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator may = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount").Nth(4);

        await Expect(may.GetByTestId("budget-line-override")).ToBeVisibleAsync();
        await Expect(may.GetByTestId("budget-line-calculated")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberOpensAYearsBudgetOnAPhone()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;

        await page.GotoAsync("/budgets");
        await page.GetByTestId("budget-create").ClickAsync();
        await Expect(page.GetByTestId("budget-grid")).ToBeVisibleAsync();

        await ItShouldNotScrollSideways();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldNotScrollSideways() =>
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberOpensAMonthsTableFromTheStripGroupedByCategoryAndGoesBackToTheGrid()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        await RecordInMarchAsync(app.Services, year, "Rates", 2300m);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-month-link").Nth(2).ClickAsync();
        await ItShouldShowMarchsTableInPlaceOfTheGrid();
        await ItShouldJudgeRatesOnItsBandWithItsText();
        await ItShouldKeepTheMonthInTheAddress();

        await page.GetByTestId("budget-month-link").Nth(2).ClickAsync();
        await ItShouldShowTheGridAgain();

        await ItShouldOpenAndCloseWithTheTileItself();
        ItShouldNotHaveBrokenTheContentSecurityPolicy();
        ItShouldHaveLoggedNoBrowserError();

        async Task ItShouldShowMarchsTableInPlaceOfTheGrid()
        {
            await Expect(page.GetByTestId("budget-month-table-title")).ToHaveTextAsync($"March {year}");
            await Expect(page.GetByTestId("budget-grid")).ToHaveCountAsync(0);
            await Expect(page.GetByTestId("budget-month-link").Nth(2)).ToHaveAttributeAsync("aria-expanded", "true");
        }

        async Task ItShouldJudgeRatesOnItsBandWithItsText()
        {
            ILocator rates = page.GetByTestId("budget-month-line").Filter(new() { HasText = "Rates" });
            (await page.GetByTestId("budget-month-category").CountAsync()).ShouldBeGreaterThan(0);
            await Expect(page.GetByTestId("budget-month-group")).ToHaveCountAsync(0);
            await Expect(rates.GetByTestId("budget-month-actual-amount")).ToHaveAttributeAsync("data-band", "well-worse");
            await Expect(rates.GetByTestId("budget-month-text")).ToHaveTextAsync("R 500.00 over this month");
        }

        async Task ItShouldKeepTheMonthInTheAddress() =>
            await page.UrlMatchesAsync($"/budgets\\?year={year}&month=3$");

        async Task ItShouldShowTheGridAgain()
        {
            await Expect(page.GetByTestId("budget-grid")).ToBeVisibleAsync();
            await Expect(page.GetByTestId("budget-month-table")).ToHaveCountAsync(0);
            await page.UrlMatchesAsync($"/budgets\\?year={year}$");
        }

        async Task ItShouldOpenAndCloseWithTheTileItself()
        {
            await page.GetByTestId("budget-month-link").Nth(3).ClickAsync();
            await Expect(page.GetByTestId("budget-month-table-title")).ToHaveTextAsync($"April {year}");
            await page.GetByTestId("budget-month-link").Nth(3).ClickAsync();
            await Expect(page.GetByTestId("budget-grid")).ToBeVisibleAsync();
        }

        void ItShouldNotHaveBrokenTheContentSecurityPolicy() => app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));

        void ItShouldHaveLoggedNoBrowserError() => app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMonthsTableIsLegibleOnAPhoneInTheDarkTheme()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        await RecordInMarchAsync(app.Services, year, "Rates", 2300m);

        await page.GotoAsync($"/budgets?year={year}&month=3&open=all");
        await Expect(page.GetByTestId("budget-month-table")).ToBeVisibleAsync();

        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    // A payment on a line in March, created through the persistence seam
    private static async Task RecordInMarchAsync(IServiceProvider services, int year, string lineName, decimal amount)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        using IServiceScope scope = services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, cancellation);
        Line line = budget.Lines.Single(l => l.Name == lineName);
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Browser Payer");

        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(year, 3, 10),
            Money.Create(amount, "ZAR").Value,
            member.Id,
            null,
            [new NewPaymentSplit(new LineId(line.Id.Value), null, Money.Create(amount, "ZAR").Value)])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(cancellation);
    }

    [Test]
    public async Task AMemberTiesAChangeToANewTriggerAndMovingTheTriggerMovesTheChange()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator rates = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator panel = page.GetByTestId("budget-adjust-panel");

        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-conditional").ClickAsync();
        await ItShouldOfferOnlyANewTriggerAndRefuseItWithoutANameOrAValue();
        await panel.GetByTestId("adjust-conditional-new-name").FillAsync("New job");
        await panel.GetByTestId("adjust-conditional-new-month").SelectOptionAsync("6");
        await panel.GetByTestId("adjust-conditional-value").FillAsync("10");
        await panel.GetByTestId("adjust-save").ClickAsync();
        await ItShouldRaiseJuneOnwardsWithTheCLetter();

        await page.GetByTestId("budget-rail-triggers").ClickAsync();
        await Expect(page.GetByTestId("budget-trigger-name")).ToHaveTextAsync("New job");
        await page.GetByTestId("budget-trigger-edit").ClickAsync();
        await page.GetByTestId("budget-trigger-edit-month").SelectOptionAsync("8");
        await page.GetByTestId("budget-trigger-edit-save").ClickAsync();
        await ItShouldRaiseAugustOnwardsOnly();

        await page.GetByTestId("budget-rail-triggers").ClickAsync(); // the open rail covers the form
        await Expect(page.GetByTestId("budget-rail-panel")).ToHaveCountAsync(0);
        await OpenRatesAdjust();
        await panel.GetByTestId("adjust-action-conditional").ClickAsync();
        await Expect(panel.GetByTestId("adjust-conditional-change-rate")).ToHaveTextAsync("+10%");
        await Expect(panel.GetByTestId("adjust-conditional-change-trigger")).ToHaveTextAsync($"once New job happens, expected August {year}");
        await Expect(panel.GetByTestId("adjust-conditional-trigger").Locator("option")).ToHaveTextAsync([$"New job, August {year}", "A new trigger"]);
        await panel.GetByRole(AriaRole.Button, new() { Name = "Remove the change that follows New job" }).ClickAsync();
        await ItShouldRestoreTheBaselineAndRemoveTheLetter();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task OpenRatesAdjust()
        {
            if (await page.GetByTestId("budget-plan-form").CountAsync() == 0)
            {
                await page.GetByTestId("budget-category-edit").First.ClickAsync();
            }

            await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
            await Expect(panel.GetByTestId("budget-adjust-panel-title")).ToHaveTextAsync("Rates");
        }

        async Task ItShouldOfferOnlyANewTriggerAndRefuseItWithoutANameOrAValue()
        {
            await Expect(panel.GetByTestId("adjust-conditional-trigger").Locator("option")).ToHaveTextAsync(["A new trigger"]);
            await panel.GetByTestId("adjust-save").ClickAsync();
            await Expect(panel.GetByTestId("error-adjust-conditional-new-name")).ToContainTextAsync("Name the trigger");
            await Expect(panel.GetByTestId("error-adjust-conditional-value")).ToContainTextAsync("Enter a percentage");
            await Expect(rates.Nth(5).GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }

        async Task ItShouldRaiseJuneOnwardsWithTheCLetter()
        {
            await Expect(page.GetByText("Saved a change on Rates once New job happens.")).ToBeVisibleAsync();
            await Expect(rates.Nth(4)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates.Nth(5)).ToContainTextAsync("1\u00a0980.00");
            await Expect(rates.Nth(5).GetByTestId("budget-line-layers")).ToHaveTextAsync("BC");
            await Expect(rates.Nth(11)).ToContainTextAsync("1\u00a0980.00");
        }

        async Task ItShouldRaiseAugustOnwardsOnly()
        {
            await Expect(page.GetByText("Saved New job.")).ToBeVisibleAsync();
            await Expect(rates.Nth(5)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates.Nth(6)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(rates.Nth(7)).ToContainTextAsync("1\u00a0980.00");
            await Expect(rates.Nth(7).GetByTestId("budget-line-layers")).ToHaveTextAsync("BC");
        }

        async Task ItShouldRestoreTheBaselineAndRemoveTheLetter()
        {
            await Expect(page.GetByText("Removed the change on Rates that follows a trigger.")).ToBeVisibleAsync();
            await Expect(rates.Nth(7)).ToHaveTextAsync(Planned("1\u00a0800.00"));
            await Expect(page.GetByTestId("budget-line-layers")).ToHaveCountAsync(0);
        }
    }

    [Test]
    public async Task AMemberPutsBackATriggerCopiedAsHappenedAndNextYearShowsTheOldAmountsAndTheTriggerExpected()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            BudgetTriggerHandlers triggers = scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>();
            BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            TriggerDto school = (await triggers.AddAsync(year, new AddTriggerRequest("New school", 8), cancellation)).Value;
            (await plan.AddConditionalChangeAsync(year, rates, new ConditionalChangeRequest(school.Id, 10m, null), cancellation)).IsSuccess.ShouldBeTrue();
            (await triggers.RealizeAsync(year, school.Id, cancellation)).IsSuccess.ShouldBeTrue();
            (await budgets.CopyToNextYearAsync(year, null, cancellation)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&panel=triggers&open=all");
        await page.GetByTestId("budget-trigger").First.GetByTestId("budget-trigger-not-happened").ClickAsync();
        await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync($"New school is expected again, here and in {year + 1}.");

        await page.GotoAsync($"/budgets?year={year + 1}&panel=triggers&open=all");
        await Expect(page.GetByTestId("budget-trigger").First.GetByTestId("budget-trigger-state")).ToHaveTextAsync("Expected");
        await Expect(page.GetByTestId("budget-trigger").First.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"August {year + 1}");
        await Expect(page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" })).ToContainTextAsync(new Regex("1.800"));

        app.CspViolations.ShouldBeEmpty();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberPutsBackATriggerFromNextYearsCarriedAsHappenedListAndThePlanAndTheTriggersFollow()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            BudgetTriggerHandlers triggers = scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>();
            BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            TriggerDto school = (await triggers.AddAsync(year, new AddTriggerRequest("New school", 8), cancellation)).Value;
            (await plan.AddConditionalChangeAsync(year, rates, new ConditionalChangeRequest(school.Id, 10m, null), cancellation)).IsSuccess.ShouldBeTrue();
            (await triggers.RealizeAsync(year, school.Id, cancellation)).IsSuccess.ShouldBeTrue();
            (await budgets.CopyToNextYearAsync(year, null, cancellation)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year + 1}&panel=triggers&open=all");
        ILocator folded = page.GetByTestId("budget-folded-triggers-list").GetByTestId("budget-trigger");
        await Expect(folded.GetByTestId("budget-trigger-name")).ToHaveTextAsync("New school");
        await Expect(folded.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"August {year + 1}");
        await folded.GetByTestId("budget-trigger-not-happened").ClickAsync();
        await app.HtmxIdleAsync();

        await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("New school is expected again.");
        await Expect(page.GetByTestId("budget-folded-triggers")).ToHaveCountAsync(0);
        ILocator listed = page.GetByTestId("budget-triggers-list").GetByTestId("budget-trigger");
        await Expect(listed.GetByTestId("budget-trigger-name")).ToHaveTextAsync("New school");
        await Expect(listed.GetByTestId("budget-trigger-state")).ToHaveTextAsync("Expected");
        await Expect(page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" })).ToContainTextAsync(new Regex("1.800"));

        app.CspViolations.ShouldBeEmpty();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberWorkingOnAProposalMovesATriggerSeesTheLineFollowAndThePlansMonthAgainAfterStopping()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            TriggerDto job = (await scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>()
                .AddAsync(year, new AddTriggerRequest("New job", 6), cancellation)).Value;
            (await plan.AddConditionalChangeAsync(year, rates, new ConditionalChangeRequest(job.Id, 10m, null), cancellation)).IsSuccess.ShouldBeTrue();
            (await scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>()
                .CreateAsync(year, new CreateProposalRequest("Later start"), cancellation)).IsSuccess.ShouldBeTrue();
        }

        ILocator amounts = page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" }).GetByTestId("budget-line-amount");
        ILocator trigger = page.GetByTestId("budget-trigger");
        await page.GotoAsync($"/budgets?year={year}&panel=proposals&open=all");
        await page.GetByTestId("budget-proposal-work").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToContainTextAsync("Working on Later start");
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-rail-triggers").ClickAsync();

        await trigger.GetByTestId("budget-trigger-edit").ClickAsync();
        await page.GetByTestId("budget-trigger-edit-month").SelectOptionAsync("8");
        await page.GetByTestId("budget-trigger-edit-save").ClickAsync();
        await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync("Staged New job into Later start.");
        await Expect(trigger.GetByTestId("budget-trigger-was-month")).ToHaveTextAsync($"Was June {year}");
        await Expect(trigger.GetByTestId("budget-trigger-month")).ToContainTextAsync($"August {year}");
        await Expect(amounts.Nth(5).GetByTestId("budget-line-now")).ToHaveCountAsync(1); // June, no longer raised
        await Expect(amounts.Nth(6).GetByTestId("budget-line-now")).ToHaveCountAsync(1);
        await Expect(amounts.Nth(7).GetByTestId("budget-line-now")).ToHaveCountAsync(0); // August is raised either way
        await app.HtmxIdleAsync();

        await trigger.GetByTestId("budget-trigger-realize").ClickAsync();
        await Expect(page.GetByTestId("mnl-toast").Last).ToContainTextAsync("Marking a trigger records what happened");

        // The panel folds when the pointer leaves it, which swaps the frame, so close it before pressing Stop
        await page.GetByTestId("budget-rail-close").ClickAsync();
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-work-stop").ClickAsync();
        await Expect(page.GetByTestId("budget-work-banner")).ToHaveCountAsync(0);
        await app.HtmxIdleAsync();
        await page.GetByTestId("budget-rail-triggers").ClickAsync();
        await Expect(trigger.GetByTestId("budget-trigger-month")).ToHaveTextAsync($"June {year}");
        await Expect(trigger.GetByTestId("budget-trigger-was-month")).ToHaveCountAsync(0);
        await Expect(amounts.Nth(5).GetByTestId("budget-line-now")).ToHaveCountAsync(0);

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task TheConditionalChangeFormIsLegibleOnAPhoneInTheDarkTheme()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 },
            colorScheme: ColorScheme.Dark);
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
            BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();
            BudgetTriggerHandlers triggers = scope.ServiceProvider.GetRequiredService<BudgetTriggerHandlers>();
            Guid rates = (await plan.GetAsync(year, cancellation))!.Categories.Single().Lines.Single(l => l.Name == "Rates").Id;
            TriggerDto job = (await triggers.AddAsync(year, new AddTriggerRequest("A new job with a rather long name that could crowd the row", 6), cancellation)).Value;
            (await plan.AddConditionalChangeAsync(year, rates, new ConditionalChangeRequest(job.Id, 10m, null), cancellation)).IsSuccess.ShouldBeTrue();
        }

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator panel = page.GetByTestId("budget-adjust-panel");
        await page.GetByTestId("budget-category-edit").First.ClickAsync();
        await page.GetByTestId("budget-plan-form").GetByTestId("plan-line-adjust").First.ClickAsync();
        await panel.GetByTestId("adjust-action-conditional").ClickAsync();

        await Expect(panel.GetByTestId("adjust-conditional-change")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-conditional-change-remove")).ToBeVisibleAsync();
        await ItShouldBeAStyledChangeList(panel.GetByTestId("adjust-conditional-changes"));
        await Expect(panel.GetByTestId("adjust-conditional-trigger")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-conditional-new-name")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-conditional-value")).ToBeVisibleAsync();
        await Expect(panel.GetByTestId("adjust-save")).ToBeVisibleAsync();
        (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth")).ShouldBeTrue();
        (await panel.GetByTestId("adjust-conditional-trigger").EvaluateAsync<bool>("e => e.scrollWidth <= e.parentElement.clientWidth")).ShouldBeTrue();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task AMemberCopiesASetUpYearToNextYearThroughTheChecklist()
    {
        int year = TestYears.NextWithTheYearAfter();
        await using AppSession app = await browser.StartAsync(fixture.CreateFactory(BudgetOn, MidMarch(year)));
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await page.GetByTestId("budget-rail-year").ClickAsync();
        await page.GetByTestId("budget-copy-link").ClickAsync();
        await Expect(page.GetByTestId("budget-copy-title")).ToHaveTextAsync($"Copy {year} to {year + 1}");
        await Expect(page.GetByTestId("budget-copy-summary")).ToContainTextAsync("Overrides and actuals stay behind.");

        await page.GetByTestId("budget-copy-confirm").ClickAsync();
        await page.UrlMatchesAsync($"/budgets\\?year={year + 1}$");
        await Expect(page.GetByTestId("budget-title")).ToHaveTextAsync($"{year + 1} budget");
        await Expect(page.GetByTestId("mnl-toast").Last).ToHaveTextAsync($"The {year + 1} budget is ready.");
        await page.GetByTestId("budget-category-toggle").First.ClickAsync();
        await Expect(page.GetByTestId("budget-line-row").Filter(new() { HasText = "Rates" })).ToContainTextAsync(new Regex("1.800"));

        app.CspViolations.ShouldBeEmpty();
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));
    }

    [Test]
    public async Task OnAPhoneTheCategoryColumnIsANarrowStripThatTheToggleWidensAndNarrowsAgain()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 });
        IPage page = app.Page;
        await HomeWithLinesAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&open=all");
        ILocator header = page.GetByTestId("budget-grid").Locator("thead th").First;
        ILocator toggle = page.GetByTestId("budget-grid").GetByTestId("budget-names-toggle");
        await ItShouldFoldTheColumnToAboutSixAndAHalfRem(header);
        await ItShouldShowTwoMonthsBesideIt();

        await toggle.ClickAsync();
        await ItShouldWidenTheColumn(header, toggle);
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await ItShouldFoldTheColumnToAboutSixAndAHalfRem(header);

        await toggle.ClickAsync();
        await page.GotoAsync($"/budgets?year={year}&month=3&open=all");
        await ItShouldWidenTheColumn(page.GetByTestId("budget-month-table").Locator("thead th").First, page.GetByTestId("budget-month-table").GetByTestId("budget-names-toggle"));

        app.CspViolations.ShouldBeEmpty(string.Join(" || ", app.CspViolations));
        app.BrowserErrors.ShouldBeEmpty(string.Join(" || ", app.BrowserErrors));

        async Task<double> WidthInRem(ILocator column) => await column.EvaluateAsync<double>(
            "el => el.getBoundingClientRect().width / parseFloat(getComputedStyle(document.documentElement).fontSize)");

        async Task ItShouldFoldTheColumnToAboutSixAndAHalfRem(ILocator column)
        {
            await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "false");
            (await WidthInRem(column)).ShouldBe(6.5, 0.3);
        }

        async Task ItShouldShowTwoMonthsBesideIt()
        {
            ILocator scroll = page.GetByTestId("budget-grid").Locator(".budget-grid__scroll");
            double visible = await page.EvaluateAsync<double>(
                @"() => {
                    const scroll = document.querySelector('.budget-grid__scroll').getBoundingClientRect();
                    const months = [...document.querySelectorAll('[data-testid=budget-grid-month]')];
                    return months.filter(m => m.getBoundingClientRect().right <= scroll.right + 1).length;
                }");
            visible.ShouldBeGreaterThanOrEqualTo(2);
            (await scroll.IsVisibleAsync()).ShouldBeTrue();
        }

        async Task ItShouldWidenTheColumn(ILocator column, ILocator button)
        {
            await Expect(button).ToHaveAttributeAsync("aria-pressed", "true");
            (await WidthInRem(column)).ShouldBeGreaterThan(9);
        }
    }

    private const string LongCategory = "A very long category name that keeps going and going";

    // A budget with a short and a very long category name; the short one plans R99 999 999.00 in December
    private static async Task LongNameAndHugeNetAsync(IServiceProvider services, int year)
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        User member = await UserApiTestData.ProvisionUserAsync(
            services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Browser Member");

        using IServiceScope scope = services.CreateScope();
        BudgetHandlers budgets = scope.ServiceProvider.GetRequiredService<BudgetHandlers>();
        BudgetLineHandlers lines = scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>();
        BudgetPlanHandlers plan = scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>();

        (await budgets.CreateAsync(year, cancellation)).IsSuccess.ShouldBeTrue();
        Guid home = (await budgets.AddCategoryAsync(year, "Home", null, cancellation)).Value.Id;
        (await budgets.AddCategoryAsync(year, LongCategory, null, cancellation)).IsSuccess.ShouldBeTrue();
        Result<LineDto, BudgetError> added = await lines.AddLineAsync(
            year,
            new AddLineRequest(home, "Bond", LineDirection.Expense, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            cancellation);
        (await plan.CommitAsync(year, new CommitRequest(12, [new LineAmountDto(added.Value.Id, 99_999_999m)]), cancellation)).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public async Task TheStripFitsAHugeNetAndALongCategoryNameKeepsItsPencilOnOneLine()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 1440, Height = 900 });
        IPage page = app.Page;
        await LongNameAndHugeNetAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}");
        ILocator rows = page.GetByTestId("budget-category-row");
        ILocator shortRow = rows.Filter(new() { HasText = "Home" });
        ILocator longRow = rows.Filter(new() { HasText = "A very long" });

        await ItShouldFitEveryTileWithoutClipping();
        await ItShouldShowOnlyTheNameAndNetOfATileWithTheStateForAScreenReader();
        await ItShouldKeepTheLongNameAndItsPencilOnOneLineAsHighAsAShortOne();
        await ItShouldFoldACategoryToOneLine();

        async Task ItShouldFitEveryTileWithoutClipping()
        {
            await Expect(page.GetByTestId("budget-month-year")).ToContainTextAsync("99\u00a0999\u00a0999.00");
            string clipped = await page.EvaluateAsync<string>(
                @"() => {
                    const strip = document.querySelector('[data-testid=budget-month-strip]');
                    const over = [...strip.children].filter(tile => [...tile.querySelectorAll('*')]
                        .filter(el => !el.closest('.mnl-visually-hidden'))
                        .some(el => el.getBoundingClientRect().right > tile.getBoundingClientRect().right + 0.5))
                        .map(tile => tile.innerText.replace(/\\s+/g, ' ') + ' w=' + tile.getBoundingClientRect().width);
                    return strip.scrollWidth > strip.clientWidth ? 'scrolls ' + strip.scrollWidth + '>' + strip.clientWidth + ' ' + over.join(';') : over.join(';');
                }");
            clipped.ShouldBeEmpty();
        }

        async Task ItShouldShowOnlyTheNameAndNetOfATileWithTheStateForAScreenReader()
        {
            ILocator march = page.GetByTestId("budget-month").Nth(2);
            await Expect(march.GetByTestId("budget-month-state")).ToHaveClassAsync(new Regex("mnl-visually-hidden"));
            (await march.GetByTestId("budget-month-state").TextContentAsync())!.ShouldContain("This month");
            await Expect(page.GetByTestId("budget-month").Nth(0).GetByTestId("budget-month-state")).ToHaveClassAsync(new Regex("mnl-visually-hidden"));
        }

        async Task ItShouldKeepTheLongNameAndItsPencilOnOneLineAsHighAsAShortOne()
        {
            ILocator name = longRow.GetByTestId("budget-category-name");
            await Expect(name).ToHaveAttributeAsync("title", LongCategory);
            ILocator pencil = longRow.GetByTestId("budget-category-edit");
            await Expect(pencil).ToBeVisibleAsync();
            LocatorBoundingBoxResult nameBox = (await name.BoundingBoxAsync())!;
            LocatorBoundingBoxResult pencilBox = (await pencil.BoundingBoxAsync())!;
            (pencilBox.Y + pencilBox.Height / 2).ShouldBeInRange(nameBox.Y, nameBox.Y + nameBox.Height);
            pencilBox.X.ShouldBeGreaterThanOrEqualTo(nameBox.X + nameBox.Width - 1);
            (await name.EvaluateAsync<bool>("e => e.scrollWidth > e.clientWidth")).ShouldBeTrue("the long name is cut short");
            (await longRow.BoundingBoxAsync())!.Height.ShouldBe((await shortRow.BoundingBoxAsync())!.Height, 0.5);
        }

        async Task ItShouldFoldACategoryToOneLine() =>
            (await shortRow.BoundingBoxAsync())!.Height.ShouldBeLessThan(42);
    }

    [Test]
    public async Task APhoneScrollsTheStripToTheSelectedTileAndTheGridShowsAStandInInTheDashedStyle()
    {
        int year = TestYears.Next();
        await using AppSession app = await browser.StartAsync(
            fixture.CreateFactory(BudgetOn, MidMarch(year)),
            viewport: new ViewportSize { Width = 390, Height = 844 });
        IPage page = app.Page;
        await LongNameAndHugeNetAsync(app.Services, year);

        await page.GotoAsync($"/budgets?year={year}&month=12");
        await ItShouldBringTheSelectedTileIntoView();

        await page.GotoAsync($"/budgets?year={year}&open=all");
        await ItShouldNotAddALineForThePencilInTheNarrowColumn();
        await ItShouldDrawAStandInTransparentWithADashedOutline();

        async Task ItShouldBringTheSelectedTileIntoView()
        {
            await Expect(page.GetByTestId("budget-month").Nth(11)).ToHaveAttributeAsync("data-selected", "true");
            (await page.EvaluateAsync<bool>(
                @"() => {
                    const strip = document.querySelector('[data-testid=budget-month-strip]').getBoundingClientRect();
                    const tile = document.querySelector('[data-selected=true]').getBoundingClientRect();
                    return tile.left >= strip.left - 1 && tile.right <= strip.right + 1;
                }")).ShouldBeTrue();
        }

        async Task ItShouldNotAddALineForThePencilInTheNarrowColumn()
        {
            ILocator row = page.GetByTestId("budget-category-row").Filter(new() { HasText = "Home" });
            (await row.BoundingBoxAsync())!.Height.ShouldBeLessThan(42);
        }

        async Task ItShouldDrawAStandInTransparentWithADashedOutline()
        {
            ILocator standIn = page.Locator("[data-testid=budget-actual][data-standin=true]").First;
            await Expect(standIn).ToHaveCountAsync(1);
            (await standIn.EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor")).ShouldBe("rgba(0, 0, 0, 0)");
            (await standIn.EvaluateAsync<string>("e => getComputedStyle(e).outlineStyle")).ShouldBe("dashed");
        }
    }
}
