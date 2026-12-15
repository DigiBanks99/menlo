using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// A category's form under its row in the budget grid: each line's amount from one month, against a real PostgreSQL
/// database. The current month is July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPlanFormPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberOpensACategorysForm()
    {
        await using Household household = await HouseholdAsync();
        HttpClient client = household.Client;
        int year = household.Year;
        await household.CommitAsync(7, (household.Municipal, 2200m));
        await household.CommitAsync(9, (household.Municipal, 2500m));

        IHtmlDocument closed = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();
        HttpResponseMessage response = await client.GetAsync($"/budgets?year={year}&edit={household.Water}&open=all", Cancellation);
        IHtmlDocument page = await response.DocumentAsync();
        IElement[] rows = [.. page.ByTestId("budget-grid").QuerySelectorAll("tbody tr")];
        IElement form = page.ByTestId("budget-plan-form");

        ItShouldGiveEveryCategoryAPencilAndNoOtherControl();
        ItShouldOpenNoFormUntilAPencilIsUsed();
        ItShouldOpenTheFormUnderTheCategorysRow();
        ItShouldOfferNoMonthBeforeThisMonth();
        ItShouldShowEachLinesAmountInThisMonth();
        ItShouldPostToTheCategorysCommitsAndCancelToTheClosedPage();

        void ItShouldGiveEveryCategoryAPencilAndNoOtherControl()
        {
            IElement[] pencils = [.. closed.QuerySelectorAll("[data-testid='budget-category-edit']")];
            pencils.Length.ShouldBe(4);
            pencils[2].ShouldSatisfyAllConditions(
                p => p.LocalName.ShouldBe("a"),
                p => p.GetAttribute("href").ShouldBe($"/budgets?year={year}&open=all&edit={household.Water}"),
                p => p.GetAttribute("aria-label").ShouldBe("Edit Water"),
                p => p.GetAttribute("aria-expanded").ShouldBe("false"),
                p => p.GetAttribute("hx-get").ShouldBe($"/budgets?year={year}&open=all&edit={household.Water}"),
                p => p.GetAttribute("hx-select").ShouldBe("#budget-frame"));
            closed.QuerySelectorAll("[data-testid='budget-category-menu'], [data-testid='budget-category-add-child']").ShouldBeEmpty();
            closed.QuerySelectorAll("[data-testid='budget-category-row'] a, [data-testid='budget-category-row'] button")
                .Where(c => c.GetAttribute("data-testid") != "budget-actual")
                .Select(c => c.GetAttribute("data-testid")).Distinct().ShouldBe(["budget-category-toggle", "budget-category-edit"], ignoreOrder: true);
        }

        void ItShouldOpenNoFormUntilAPencilIsUsed() => closed.FindByTestId("budget-plan-form").ShouldBeNull();

        void ItShouldOpenTheFormUnderTheCategorysRow()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            rows.Select(r => r.GetAttribute("data-level")).ShouldBe(
                ["section", "top", "line", "section-total", "section", "top", "child", "form", "line", "line", "top", "line", "section-total"]);
            rows[6].GetAttribute("data-editing").ShouldBe("true");
            rows[6].ByTestId("budget-category-edit").GetAttribute("href").ShouldBe($"/budgets?year={year}&open=all");
            rows[7].QuerySelector("td")!.GetAttribute("colspan").ShouldBe("14");
            form.ByTestId("budget-plan-form-title").TextContent.Trim().ShouldBe("Water");
        }

        void ItShouldOfferNoMonthBeforeThisMonth()
        {
            IHtmlSelectElement from = (IHtmlSelectElement)form.ByTestId("plan-from-month");
            from.Options.Select(o => o.Text).ShouldBe(
                [$"July {year}", $"August {year}", $"September {year}", $"October {year}", $"November {year}", $"December {year}"]);
            from.Value.ShouldBe("7");
        }

        void ItShouldShowEachLinesAmountInThisMonth()
        {
            IElement[] lines = [.. form.QuerySelectorAll("[data-testid='plan-line']")];
            lines.Select(l => l.QuerySelector("label")!.TextContent.Trim()).ShouldBe(["Municipal water", "Sewerage"]);
            lines.Select(l => l.ByTestId("plan-line-amount").GetAttribute("value")).ShouldBe(["2200", "0"]);
            lines.Select(l => l.QuerySelector("input[name=lineId]")!.GetAttribute("value"))
                .ShouldBe([household.Municipal.ToString(), household.Sewerage.ToString()]);
        }

        void ItShouldPostToTheCategorysCommitsAndCancelToTheClosedPage() => form.ShouldSatisfyAllConditions(
            f => f.GetAttribute("hx-post").ShouldBe($"/budgets/{year}/categories/{household.Water}/commits"),
            f => f.ByTestId("plan-cancel").GetAttribute("href").ShouldBe($"/budgets?year={year}&open=all"),
            f => f.ByTestId("plan-save").GetAttribute("type").ShouldBe("submit"));
    }

    [Test]
    public async Task TheGridFoldsItsCategoriesAndAMemberOpensOneWithItsChevron()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;

        IHtmlDocument folded = await (await household.Client.GetAsync($"/budgets?year={year}", Cancellation)).DocumentAsync();
        IElement[] toggles = [.. folded.QuerySelectorAll("[data-testid='budget-category-toggle']")];
        string openHome = toggles[1].GetAttribute("href")!;
        IHtmlDocument opened = await (await household.Client.GetAsync(openHome, Cancellation)).DocumentAsync();
        IElement[] openRows = [.. opened.ByTestId("budget-grid").QuerySelectorAll("tbody tr")];
        IHtmlDocument waterOpen = await (await household.Client.GetAsync($"{openHome},{household.Water}", Cancellation)).DocumentAsync();
        IElement line = waterOpen.QuerySelectorAll("[data-testid='budget-line-row']")
            .First(r => r.ByTestId("budget-line-name").TextContent.Trim() == "Municipal water");

        ItShouldShowOnlyTheTopLevelCategoriesWhileFolded();
        ItShouldGiveTheChevronAnOpenAddressThatKeepsTheFrame();
        ItShouldShowTheSubcategoriesAndTheirLinesOnceOpen();
        ItShouldGiveACategoryRowOnlyTheChevronAndThePencil();
        ItShouldShowALineItsTypeTag();

        void ItShouldShowOnlyTheTopLevelCategoriesWhileFolded()
        {
            folded.QuerySelectorAll("[data-testid='budget-category-row']").Select(r => r.GetAttribute("data-level")).ShouldAllBe(l => l == "top");
            folded.QuerySelectorAll("[data-testid='budget-line-row']").ShouldBeEmpty();
            toggles.Select(t => t.GetAttribute("aria-expanded")).ShouldAllBe(e => e == "false");
        }

        void ItShouldGiveTheChevronAnOpenAddressThatKeepsTheFrame() => toggles[1].ShouldSatisfyAllConditions(
            t => openHome.ShouldStartWith($"/budgets?year={year}&open="),
            t => t.GetAttribute("hx-get").ShouldBe(openHome),
            t => t.GetAttribute("hx-select").ShouldBe("#budget-frame"));

        void ItShouldShowTheSubcategoriesAndTheirLinesOnceOpen()
        {
            openRows.Select(r => r.GetAttribute("data-level")).ShouldBe(["section", "top", "section-total", "section", "top", "child", "top", "section-total"]);
            openRows[4].ByTestId("budget-category-toggle").GetAttribute("aria-expanded").ShouldBe("true");
            opened.QuerySelectorAll("[data-testid='budget-line-row']").ShouldBeEmpty(); // Water is still folded
        }

        void ItShouldGiveACategoryRowOnlyTheChevronAndThePencil() => folded.QuerySelectorAll("[data-testid='budget-category-row']")
            .SelectMany(r => r.QuerySelectorAll("a, button"))
            .Select(c => c.GetAttribute("data-testid"))
            .Where(id => id != "budget-actual")
            .Distinct()
            .ShouldBe(["budget-category-toggle", "budget-category-edit"], ignoreOrder: true);

        void ItShouldShowALineItsTypeTag()
        {
            line.ByTestId("budget-line-type").TextContent.Trim().ShouldBe("Fixed");
            line.FindByTestId("budget-line-note").ShouldBeNull(); // nothing shapes it beyond its baseline
            line.FindByTestId("budget-line-direction").ShouldBeNull();
            line.FindByTestId("budget-line-layers").ShouldBeNull();
        }
    }

    [Test]
    public async Task AMemberChoosesAnotherMonth()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        await household.CommitAsync(7, (household.Municipal, 2200m));
        await household.CommitAsync(9, (household.Municipal, 2500m));

        HttpResponseMessage response = await household.Client.HtmxAsync(
            HttpMethod.Get,
            $"/budgets/{year}/categories/{household.Water}/commits/form?fromMonth=9&shown=7"
            + $"&lineId={household.Municipal}&amount=2200&lineId={household.Sewerage}&amount=150");
        IHtmlDocument form = await response.DocumentAsync();

        ItShouldChooseTheMonth();
        ItShouldShowTheMonthsAmountForALineLeftAlone();
        ItShouldKeepWhatWasTyped();

        void ItShouldChooseTheMonth()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            ((IHtmlSelectElement)form.ByTestId("plan-from-month")).Value.ShouldBe("9");
            form.QuerySelector("input[name=shown]")!.GetAttribute("value").ShouldBe("9");
        }

        void ItShouldShowTheMonthsAmountForALineLeftAlone() =>
            form.QuerySelectorAll("[data-testid='plan-line-amount']")[0].GetAttribute("value").ShouldBe("2500");

        void ItShouldKeepWhatWasTyped() =>
            form.QuerySelectorAll("[data-testid='plan-line-amount']")[1].GetAttribute("value").ShouldBe("150");
    }

    [Test]
    public async Task ACategoryWithARatedTaxLineShowsItReadOnly()
    {
        await using Household household = await HouseholdAsync();
        Payslip payslip = await household.AddRatedPayslipAsync(earning: 40_000m, tax: 7_000m, rate: 32.8002m);

        IHtmlDocument page = await (await household.Client.GetAsync($"/budgets?year={household.Year}&edit={payslip.Category}&open=all", Cancellation)).DocumentAsync();
        IElement form = page.ByTestId("budget-plan-form");
        IElement taxRow = form.QuerySelectorAll("[data-testid='plan-line']")
            .Single(row => row.QuerySelector("label")?.TextContent.Trim() == "PAYE");

        ItShouldShowTheAmountForTheChosenMonth();
        ItShouldShowWhatItFollows();
        ItShouldHaveNoInputAndPostNothingForIt();
        ItShouldKeepAnInputForTheOtherLines();

        void ItShouldShowTheAmountForTheChosenMonth() =>
            taxRow.ByTestId("plan-line-calculated").TextContent.Trim().ShouldBe(MoneyFormat.Rand(13_120.08m));

        void ItShouldShowWhatItFollows() => taxRow.ByTestId("plan-line-follows").TextContent.Trim().ShouldBe("32.8002% of Main job gross");

        void ItShouldHaveNoInputAndPostNothingForIt()
        {
            taxRow.QuerySelectorAll("input, select, textarea").ShouldBeEmpty();
            form.QuerySelectorAll("input[name=lineId]").Select(i => i.GetAttribute("value")).ShouldNotContain(payslip.Tax.ToString());
        }

        void ItShouldKeepAnInputForTheOtherLines() =>
            form.QuerySelectorAll("input[name=lineId]").Select(i => i.GetAttribute("value")).ShouldContain(payslip.Earning.ToString());
    }

    [Test]
    public async Task ACategoryWithARatedTaxLineSavesTheOtherLinesAndTheTaxStillFollowsItsGross()
    {
        await using Household household = await HouseholdAsync();
        Payslip payslip = await household.AddRatedPayslipAsync(earning: 40_000m, tax: 7_000m, rate: 25m);

        HttpResponseMessage saved = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{household.Year}/categories/{payslip.Category}/commits",
            [new("fromMonth", "8"), new("lineId", payslip.Earning.ToString()), new("amount", "50000")]);
        PlanLineDto earning = await household.PlanLineAsync(payslip.Earning);
        PlanLineDto tax = await household.PlanLineAsync(payslip.Tax);
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldNotBeNullOrWhiteSpace();
        earning.Months[6].ShouldBe(40_000m);
        earning.Months[7].ShouldBe(50_000m);
        tax.Months[6].ShouldBe(10_000m);
        tax.Months[7].ShouldBe(12_500m);
        tax.Percentage.ShouldNotBeNull().Rate.ShouldBe(25m);
    }

    [Test]
    public async Task APostThatStillCarriesAnAmountForTheRatedLineLeavesTheTaxLineAsItWas()
    {
        await using Household household = await HouseholdAsync();
        Payslip payslip = await household.AddRatedPayslipAsync(earning: 40_000m, tax: 7_000m, rate: 25m);

        HttpResponseMessage saved = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{household.Year}/categories/{payslip.Category}/commits",
            [
                new("fromMonth", "8"),
                new("lineId", payslip.Earning.ToString()), new("amount", "50000"),
                new("lineId", payslip.Tax.ToString()), new("amount", "1")
            ]);
        PlanLineDto earning = await household.PlanLineAsync(payslip.Earning);
        PlanLineDto tax = await household.PlanLineAsync(payslip.Tax);

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        earning.Months[7].ShouldBe(50_000m);
        tax.Months[7].ShouldBe(12_500m);
        tax.Percentage.ShouldNotBeNull().Rate.ShouldBe(25m);
    }

    [Test]
    public async Task AMemberSavesACategory()
    {
        await using Household household = await HouseholdAsync();
        HttpClient client = household.Client;
        int year = household.Year;
        await household.CommitAsync(7, (household.Car, 900m));

        HttpResponseMessage water = await client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/categories/{household.Water}/commits",
            [
                new("panel", "key"), new("shown", "8"), new("fromMonth", "8"),
                new("lineId", household.Municipal.ToString()), new("amount", "2 300,50"),
                new("lineId", household.Sewerage.ToString()), new("amount", "0")
            ]);
        PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;
        using JsonDocument location = JsonDocument.Parse(water.Headers.GetValues("HX-Location").Single());
        using JsonDocument triggers = JsonDocument.Parse(water.Triggers());

        HttpResponseMessage salary = await client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/categories/{household.Salary}/commits",
            [new("panel", ""), new("fromMonth", "7"), new("lineId", household.Pay.ToString()), new("amount", "45000")]);
        using JsonDocument lastLocation = JsonDocument.Parse(salary.Headers.GetValues("HX-Location").Single());

        ItShouldCommitEveryLineFromTheMonth();
        ItShouldMarkTheCategorySetUp();
        ItShouldSayItWasSaved();
        ItShouldOpenTheNextCategoryNotYetSetUpInTheFrame();
        ItShouldCloseTheFormWhenEveryCategoryIsSetUp();

        void ItShouldCommitEveryLineFromTheMonth()
        {
            water.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            PlanCategoryDto category = plan.Categories.Single(c => c.Id == household.Water);
            category.Lines.Single(l => l.Id == household.Municipal).Months
                .ShouldBe([0, 0, 0, 0, 0, 0, 0, 2300.50m, 2300.50m, 2300.50m, 2300.50m, 2300.50m]);
            category.Lines.Single(l => l.Id == household.Sewerage).Total.ShouldBe(0m);
        }

        void ItShouldMarkTheCategorySetUp() => plan.Categories.Single(c => c.Id == household.Water).IsSetUp.ShouldBeTrue();

        void ItShouldSayItWasSaved() =>
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe($"Saved Water from August {year}.");

        // Insurance is set up already, so Salary is next; the open side rail section stays open
        void ItShouldOpenTheNextCategoryNotYetSetUpInTheFrame() => location.RootElement.ShouldSatisfyAllConditions(
            l => l.GetProperty("path").GetString().ShouldBe($"/budgets?year={year}&panel=key&edit={household.Salary}"),
            l => l.GetProperty("target").GetString().ShouldBe("#budget-frame"),
            l => l.GetProperty("select").GetString().ShouldBe("#budget-frame"),
            l => l.GetProperty("swap").GetString().ShouldBe("outerHTML"));

        void ItShouldCloseTheFormWhenEveryCategoryIsSetUp() =>
            lastLocation.RootElement.GetProperty("path").GetString().ShouldBe($"/budgets?year={year}");
    }

    [Test]
    public async Task AnAmountWithThreeDecimalsOrAboveTheStoredMaximumShowsAFieldError()
    {
        await using Household household = await HouseholdAsync();
        HttpClient client = household.Client;
        int year = household.Year;

        HttpResponseMessage response = await client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/categories/{household.Water}/commits",
            [
                new("fromMonth", "8"),
                new("lineId", household.Municipal.ToString()), new("amount", "100.005"),
                new("lineId", household.Sewerage.ToString()), new("amount", "100000000000000000000")
            ]);
        IHtmlDocument form = await response.DocumentAsync();
        IElement[] lines = [.. form.QuerySelectorAll("[data-testid='plan-line']")];

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        lines.ShouldAllBe(l => l.TextContent.Contains("Enter an amount in rand and cents"));
        lines[0].ByTestId("plan-line-amount").GetAttribute("value").ShouldBe("100.005");
    }

    [Test]
    public async Task AMemberSavesACategoryWithMistakes()
    {
        await using Household household = await HouseholdAsync();
        HttpClient client = household.Client;
        int year = household.Year;

        HttpResponseMessage response = await client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/categories/{household.Water}/commits",
            [
                new("fromMonth", "3"),
                new("lineId", household.Municipal.ToString()), new("amount", "lots"),
                new("lineId", household.Sewerage.ToString()), new("amount", "-5")
            ]);
        IHtmlDocument form = await response.DocumentAsync();
        PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;
        IElement[] lines = [.. form.QuerySelectorAll("[data-testid='plan-line']")];

        ItShouldReturnTheFormWithItsErrors();
        ItShouldRefuseAFrozenMonth();
        ItShouldRefuseAmountsThatArentAmounts();
        ItShouldCommitNothing();

        void ItShouldReturnTheFormWithItsErrors()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            form.ByTestId("budget-plan-form").GetAttribute("hx-target").ShouldBe("this");
        }

        void ItShouldRefuseAFrozenMonth()
        {
            form.ByTestId("plan-from-month").GetAttribute("aria-invalid").ShouldBe("true");
            form.Body!.TextContent.ShouldContain("Choose a month from this month to December.");
        }

        void ItShouldRefuseAmountsThatArentAmounts()
        {
            lines[0].ByTestId("plan-line-amount").GetAttribute("value").ShouldBe("lots");
            lines[0].TextContent.ShouldContain("Enter an amount in rand, such as 2 200.00. Enter 0 to end the line.");
            lines[1].ByTestId("plan-line-amount").GetAttribute("value").ShouldBe("-5");
            lines[1].TextContent.ShouldContain("An amount can't be below zero.");
        }

        void ItShouldCommitNothing() => plan.Categories.Single(c => c.Id == household.Water).ShouldSatisfyAllConditions(
            c => c.IsSetUp.ShouldBeFalse(),
            c => c.Lines.ShouldAllBe(l => l.Total == 0m));
    }

    [Test]
    public async Task AMemberOpensTheFormOfACategoryWithNoLines()
    {
        await using Household household = await HouseholdAsync();
        CategoryDto empty = await household.AddCategoryAsync("Gifts");

        IHtmlDocument page = await (await household.Client.GetAsync($"/budgets?year={household.Year}&edit={empty.Id}&open=all", Cancellation)).DocumentAsync();
        IElement form = page.ByTestId("budget-plan-form");

        ItShouldSayItHasNoLinesYet();
        ItShouldOfferNoSave();

        void ItShouldSayItHasNoLinesYet() => form.ByTestId("budget-plan-form-message").TextContent.Trim()
            .ShouldBe("Gifts has no lines yet. Add one, then set its amount here.");

        void ItShouldOfferNoSave() => form.ShouldSatisfyAllConditions(
            f => f.FindByTestId("plan-save").ShouldBeNull(),
            f => f.FindByTestId("plan-from-month").ShouldBeNull(),
            f => f.ByTestId("plan-cancel").TextContent.Trim().ShouldBe("Close"));
    }

    [Test]
    public async Task AMemberSavesACategoryThatHasGone()
    {
        await using Household household = await HouseholdAsync();
        int year = household.Year;
        Guid gone = Guid.NewGuid();

        HttpResponseMessage saved = await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{year}/categories/{gone}/commits",
            [new("fromMonth", "8"), new("lineId", household.Municipal.ToString()), new("amount", "10")]);
        HttpResponseMessage refreshed = await household.Client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/{gone}/commits/form?fromMonth=8");
        using JsonDocument location = JsonDocument.Parse(saved.Headers.GetValues("HX-Location").Single());
        using JsonDocument triggers = JsonDocument.Parse(saved.Triggers());

        ItShouldSaySoAndReloadTheFrameWithNoFormOpen();
        ItShouldNotRefreshAFormForIt();

        void ItShouldSaySoAndReloadTheFrameWithNoFormOpen()
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            location.RootElement.GetProperty("path").GetString().ShouldBe($"/budgets?year={year}");
            triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
        }

        void ItShouldNotRefreshAFormForIt()
        {
            refreshed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            using JsonDocument refreshTriggers = JsonDocument.Parse(refreshed.Triggers());
            refreshTriggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        }
    }

    [Test]
    public async Task AMemberOpensTheSetUpChecklist()
    {
        await using Household household = await HouseholdAsync();
        HttpClient client = household.Client;
        int year = household.Year;
        CategoryDto rent = await household.AddCategoryAsync("Rent");
        await household.CommitAsync(7, (household.Car, 900m));

        IHtmlDocument closed = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();
        HttpResponseMessage response = await client.GetAsync($"/budgets?year={year}&panel=checklist&edit={household.Salary}&open=all", Cancellation);
        IHtmlDocument page = await response.DocumentAsync();
        IElement checklist = page.ByTestId("budget-checklist");
        IElement[] items = [.. checklist.QuerySelectorAll("[data-testid='budget-checklist-item']")];

        await household.CommitAsync(7, (household.Municipal, 2200m), (household.Pay, 45000m));
        IElement after = (await (await client.GetAsync($"/budgets?year={year}&panel=checklist&open=all", Cancellation)).DocumentAsync())
            .ByTestId("budget-checklist");

        ItShouldShowNoChecklistUntilItsSectionIsOpen();
        ItShouldCountTheCategoriesThatHoldLines();
        ItShouldListThoseNotSetUpInTheGridsOrder();
        ItShouldOpenEachOnesFormInTheFrameAndKeepTheChecklistOpen();
        ItShouldMarkTheOneWhoseFormIsOpen();
        ItShouldCountAgainOnceMoreAreSetUp();

        void ItShouldShowNoChecklistUntilItsSectionIsOpen() => closed.FindByTestId("budget-checklist").ShouldBeNull();

        // Home has a subcategory, so it isn't counted; Rent has no lines yet, so it is
        void ItShouldCountTheCategoriesThatHoldLines()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            page.QuerySelector("#budget-rail-heading")!.TextContent.Trim().ShouldBe("Set-up checklist");
            checklist.ByTestId("budget-checklist-summary").TextContent.ShouldContain("1 of 4 set up");
            checklist.QuerySelector("progress")!.GetAttribute("value").ShouldBe("25");
        }

        void ItShouldListThoseNotSetUpInTheGridsOrder()
        {
            items.Select(i => i.TextContent.Trim()).ShouldBe(["Water", "Rent", "Salary"]);
            checklist.FindByTestId("budget-checklist-message").ShouldBeNull();
        }

        void ItShouldOpenEachOnesFormInTheFrameAndKeepTheChecklistOpen() => items[1].ShouldSatisfyAllConditions(
            i => i.LocalName.ShouldBe("a"),
            i => i.GetAttribute("href").ShouldBe($"/budgets?year={year}&panel=checklist&open=all&edit={rent.Id}"),
            i => i.GetAttribute("hx-get").ShouldBe($"/budgets?year={year}&panel=checklist&open=all&edit={rent.Id}"),
            i => i.GetAttribute("hx-select").ShouldBe("#budget-frame"),
            i => i.GetAttribute("title").ShouldBe("Set up Rent"));

        void ItShouldMarkTheOneWhoseFormIsOpen()
        {
            items.Select(i => i.GetAttribute("aria-current")).ShouldBe([null, null, "page"]);
            page.ByTestId("budget-plan-form-title").TextContent.Trim().ShouldBe("Salary");
        }

        void ItShouldCountAgainOnceMoreAreSetUp()
        {
            after.ByTestId("budget-checklist-summary").TextContent.ShouldContain("3 of 4 set up");
            after.QuerySelectorAll("[data-testid='budget-checklist-item']").Select(i => i.TextContent.Trim()).ShouldBe(["Rent"]);
        }
    }

    [Test]
    public async Task TheSetUpChecklistHasNothingLeft()
    {
        await using Household household = await HouseholdAsync();
        HttpClient client = household.Client;
        int year = household.Year;
        await household.CommitAsync(7, (household.Municipal, 2200m), (household.Car, 900m), (household.Pay, 45000m));
        int emptyYear = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(emptyYear), Cancellation)).EnsureSuccessStatusCode();

        IElement done = (await (await client.GetAsync($"/budgets?year={year}&panel=checklist&open=all", Cancellation)).DocumentAsync())
            .ByTestId("budget-checklist");
        IElement empty = (await (await client.GetAsync($"/budgets?year={emptyYear}&panel=checklist&open=all", Cancellation)).DocumentAsync())
            .ByTestId("budget-checklist");

        ItShouldSayEveryCategoryIsSetUpAndListNone();
        ItShouldSayThereAreNoCategoriesYetAndListNone();

        void ItShouldSayEveryCategoryIsSetUpAndListNone() => done.ShouldSatisfyAllConditions(
            c => c.ByTestId("budget-checklist-summary").TextContent.ShouldContain("3 of 3 set up"),
            c => c.QuerySelector("progress")!.GetAttribute("value").ShouldBe("100"),
            c => c.ByTestId("budget-checklist-message").TextContent.Trim().ShouldBe("Every category is set up."),
            c => c.QuerySelector("ul").ShouldBeNull());

        void ItShouldSayThereAreNoCategoriesYetAndListNone() => empty.ShouldSatisfyAllConditions(
            c => c.ByTestId("budget-checklist-summary").TextContent.ShouldContain("0 of 0 set up"),
            c => c.QuerySelector("progress")!.GetAttribute("value").ShouldBe("0"),
            c => c.ByTestId("budget-checklist-message").TextContent.Trim()
                .ShouldBe("No categories yet. Add one in Year tools, then plan its lines."),
            c => c.QuerySelector("ul").ShouldBeNull());
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        Guid category = Guid.NewGuid();

        HttpResponseMessage form = await client.HtmxAsync(HttpMethod.Get, $"/budgets/2026/categories/{category}/commits/form");
        HttpResponseMessage save = await client.HtmxAsync(HttpMethod.Post, $"/budgets/2026/categories/{category}/commits", [new("fromMonth", "8")]);

        ItShouldFindNeither();

        void ItShouldFindNeither()
        {
            form.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            save.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    // A budget with Home > Water (two lines), Insurance (one line) and Salary (one income line), on 15 July
    private async Task<Household> HouseholdAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(NoRedirects, Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Plan Form Member");

        Household household = new(factory, client, year, member);
        CategoryDto home = await household.AddCategoryAsync("Home");
        CategoryDto water = await household.AddCategoryAsync("Water", home.Id);
        CategoryDto insurance = await household.AddCategoryAsync("Insurance");
        CategoryDto salary = await household.AddCategoryAsync("Salary");
        household.Water = water.Id;
        household.Salary = salary.Id;
        household.Municipal = await household.AddLineAsync(water.Id, "Municipal water", LineDirection.Expense);
        household.Sewerage = await household.AddLineAsync(water.Id, "Sewerage", LineDirection.Expense);
        household.Car = await household.AddLineAsync(insurance.Id, "Car", LineDirection.Expense);
        household.Pay = await household.AddLineAsync(salary.Id, "Pay", LineDirection.Income);
        return household;
    }

    // A payslip's category and its earnings and tax lines
    private sealed record Payslip(Guid Category, Guid Earning, Guid Tax);

    // An app with the budget on and a budget for the year, a client signed in to it, and the household's categories
    private sealed class Household(PostgresTestWebApplicationFactory factory, HttpClient client, int year, User member) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public Guid Water { get; set; }

        public Guid Salary { get; set; }

        public Guid Municipal { get; set; }

        public Guid Sewerage { get; set; }

        public Guid Car { get; set; }

        public Guid Pay { get; set; }

        public async Task<CategoryDto> AddCategoryAsync(string name, Guid? parentId = null)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name, parentId), Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
        }

        public async Task<Guid> AddLineAsync(Guid categoryId, string name, LineDirection direction)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(categoryId, name, direction, LineType.Fixed, [new PayerDto(member.Id.Value, 100)], new BeneficiaryDto(Household: true)),
                Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        }

        // A payslip with an earnings line and a tax line at a rate of its gross, planned from the current month
        public async Task<Payslip> AddRatedPayslipAsync(decimal earning, decimal tax, decimal rate)
        {
            HttpResponseMessage created = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/payslips", new CreatePayslipRequest(member.Id.Value, "Main job"), Cancellation);
            created.EnsureSuccessStatusCode();
            PayslipDto payslip = (await created.Content.ReadFromJsonAsync<PayslipDto>(Cancellation))!;
            Guid category = payslip.NetPay.CategoryId;
            Guid earningId = await AddPayslipLineAsync(category, payslip.Id, "Salary", LineDirection.Income, PayslipKind.Earning);
            Guid taxId = await AddPayslipLineAsync(category, payslip.Id, "PAYE", LineDirection.Expense, PayslipKind.Tax);
            await CommitAsync(7, (earningId, earning), (taxId, tax));
            HttpResponseMessage rated = await client.PatchAsync(
                $"/api/budgets/{year}/lines/{taxId}",
                new StringContent($$$"""{"percentage": {"rate": {{{rate.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}, "basePayslipId": "{{{payslip.Id}}}"}}""", System.Text.Encoding.UTF8, "application/json"),
                Cancellation);
            rated.EnsureSuccessStatusCode();
            return new Payslip(category, earningId, taxId);
        }

        public async Task<PlanLineDto> PlanLineAsync(Guid lineId)
        {
            PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Cancellation))!;
            return plan.Categories.SelectMany(c => c.Lines).Single(l => l.Id == lineId);
        }

        private async Task<Guid> AddPayslipLineAsync(Guid categoryId, Guid payslipId, string name, LineDirection direction, PayslipKind kind)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/lines",
                new AddLineRequest(categoryId, name, direction, LineType.Fixed, null, null, PayslipId: payslipId, PayslipKind: kind),
                Cancellation);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
        }

        public async Task CommitAsync(int fromMonth, params (Guid LineId, decimal Amount)[] amounts) =>
            (await client.PostAsJsonAsync(
                $"/api/budgets/{year}/commits",
                new CommitRequest(fromMonth, [.. amounts.Select(a => new LineAmountDto(a.LineId, a.Amount))]),
                Cancellation)).EnsureSuccessStatusCode();

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
