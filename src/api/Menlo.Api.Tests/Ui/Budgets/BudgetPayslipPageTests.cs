using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// A member's payslips in their personal view, and putting a line in a payslip with its kind from the line panel,
/// against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPayslipPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMembersViewShowsTheirPayslipInsideIncomeWithItsGroupsInTheOrderAPayslipReads()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={setUp.Year}&view={setUp.Anna.Id.Value}&open=all", Cancellation)).DocumentAsync();
        IElement grid = document.ByTestId("budget-grid");
        IElement payslip = grid.ByTestId("budget-payslip");

        ItShouldNameThePayslip();
        ItShouldSitInsideTheIncomeSection();
        ItShouldGroupTheLinesByKindInTheOrderAPayslipReads();
        ItShouldShowTheRequirementsTaxableIncomeAndNetPay();
        ItShouldShowEachLinesYear();
        ItShouldShowNoPayslipTableAboveTheGrid();

        void ItShouldNameThePayslip() => payslip.ByTestId("budget-payslip-name").TextContent.Trim().ShouldBe("Main job");

        void ItShouldSitInsideTheIncomeSection()
        {
            IElement[] rows = [.. grid.QuerySelectorAll("tbody tr")];
            int heading = Array.FindIndex(rows, row => row.GetAttribute("data-testid") == "budget-section-heading" && row.GetAttribute("data-section") == "income");
            int total = Array.FindIndex(rows, row => row.GetAttribute("data-testid") == "budget-section-total" && row.GetAttribute("data-section") == "income");
            int position = Array.IndexOf(rows, payslip);

            position.ShouldBeInRange(heading + 1, total - 1);
        }

        void ItShouldGroupTheLinesByKindInTheOrderAPayslipReads() =>
            grid.QuerySelectorAll("[data-testid='budget-payslip-row']").Select(row => row.GetAttribute("data-kind")).ShouldBe(
                ["earning", "companyContribution", "deductionBeforeTax", "taxable", "tax", "deductionAfterTax", "net"]);

        void ItShouldShowTheRequirementsTaxableIncomeAndNetPay() => grid.ShouldSatisfyAllConditions(
            g => Row(g, "taxable").QuerySelectorAll("td")[0].TextContent.ShouldBe(MoneyFormat.Rand(49_000m)),
            g => Row(g, "net").QuerySelectorAll("td")[0].TextContent.ShouldBe(MoneyFormat.Rand(35_500m)),
            g => Row(g, "net").QuerySelectorAll("td")[11].TextContent.ShouldBe(MoneyFormat.Rand(35_500m)));

        void ItShouldShowEachLinesYear() => grid.ShouldSatisfyAllConditions(
            g => Row(g, "earning").ByTestId("budget-payslip-label").TextContent.ShouldBe("Salary"),
            g => Row(g, "earning").ByTestId("budget-payslip-total").TextContent.ShouldBe(MoneyFormat.Rand(600_000m)),
            g => Row(g, "net").ByTestId("budget-payslip-total").TextContent.ShouldBe(MoneyFormat.Rand(426_000m)));

        void ItShouldShowNoPayslipTableAboveTheGrid()
        {
            document.FindByTestId("budget-payslips").ShouldBeNull();
            document.QuerySelectorAll("table").ShouldHaveSingleItem();
        }
    }

    [Test]
    public async Task EveryViewShowsAPayslipInsideTheGridAndNoneAsATable()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);
        User ben = await NewMemberAsync(factory, "Ben");

        IHtmlDocument whole = await (await client.GetAsync($"/budgets?year={setUp.Year}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument household = await (await client.GetAsync($"/budgets?year={setUp.Year}&view=household&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument other = await (await client.GetAsync($"/budgets?year={setUp.Year}&view={ben.Id.Value}&open=all", Cancellation)).DocumentAsync();

        ItShouldShowThePayslipInTheWholePlanAndTheHouseholdWithItsGroups();
        ItShouldShowNoPayslipToAMemberWhoHasNone();
        ItShouldShowNoSeparateTableInAnyView();

        void ItShouldShowThePayslipInTheWholePlanAndTheHouseholdWithItsGroups()
        {
            foreach (IHtmlDocument page in new[] { whole, household })
            {
                page.ByTestId("budget-payslip").ByTestId("budget-payslip-name").TextContent.Trim().ShouldBe("Main job");
                page.QuerySelectorAll("[data-testid='budget-payslip-row']").Select(row => row.GetAttribute("data-kind")).ShouldBe(
                    ["earning", "companyContribution", "deductionBeforeTax", "taxable", "tax", "deductionAfterTax", "net"]);
            }
        }

        void ItShouldShowNoPayslipToAMemberWhoHasNone() => other.FindByTestId("budget-payslip").ShouldBeNull();

        void ItShouldShowNoSeparateTableInAnyView() => new[] { whole, household, other }
            .ShouldAllBe(page => page.FindByTestId("budget-payslips") == null && page.QuerySelectorAll("table").Count() == 1);
    }

    [Test]
    public async Task OnlyNetPayCountsTowardIncomeAndNetInEveryView()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        foreach (string view in new[] { string.Empty, "&view=household", $"&view={setUp.Anna.Id.Value}" })
        {
            IHtmlDocument page = await (await client.GetAsync($"/budgets?year={setUp.Year}{view}", Cancellation)).DocumentAsync();
            IElement income = page.QuerySelectorAll("[data-testid='budget-section-total']").Single(row => row.GetAttribute("data-section") == "income");
            IElement expenses = page.QuerySelectorAll("[data-testid='budget-section-total']").Single(row => row.GetAttribute("data-section") == "expense");
            IElement[] net = [.. page.ByTestId("budget-net-row").QuerySelectorAll("[data-testid='budget-net']")];
            IElement payslips = page.QuerySelectorAll("[data-testid='budget-category-row']").Single(row => row.ByTestId("budget-category-name").TextContent.Trim() == "Payslips");

            // Net pay is R35 500 a month; the gross, the deductions and the tax are for information
            income.QuerySelectorAll("[data-testid='budget-section-amount']")[0].PlannedText().ShouldBe(MoneyFormat.Rand(35_500m), view);
            income.QuerySelectorAll("[data-testid='budget-section-amount']")[12].PlannedText().ShouldBe(MoneyFormat.Rand(426_000m), view);
            expenses.QuerySelectorAll("[data-testid='budget-section-amount']")[0].PlannedText().ShouldBe(MoneyFormat.Rand(0m), view);
            net[0].TextContent.ShouldContain(MoneyFormat.Rand(35_500m), customMessage: view);
            net[12].TextContent.ShouldContain(MoneyFormat.Rand(426_000m), customMessage: view);

            // Folded, the category adds up the net pay under it and nothing else
            payslips.QuerySelectorAll("[data-testid='budget-category-amount']")[0].PlannedText().ShouldBe(MoneyFormat.Rand(35_500m), view);
            payslips.ByTestId("budget-category-total").TextContent.Trim().ShouldBe(MoneyFormat.Rand(426_000m), view);
        }
    }

    [Test]
    public async Task APayslipRowFoldsAndOpensWithItsOwnAddress()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        IHtmlDocument categoryOpen = await (await client.GetAsync($"/budgets?year={setUp.Year}&open={setUp.Category}", Cancellation)).DocumentAsync();
        IElement toggle = categoryOpen.ByTestId("budget-payslip-toggle");
        IHtmlDocument payslipOpen = await (await client.GetAsync(toggle.GetAttribute("href")!, Cancellation)).DocumentAsync();

        ItShouldShowAFoldedPayslipAsItsNetPayOnly();
        ItShouldOpenItToItsGroups();

        void ItShouldShowAFoldedPayslipAsItsNetPayOnly()
        {
            toggle.GetAttribute("aria-expanded").ShouldBe("false");
            categoryOpen.ByTestId("budget-payslip").QuerySelectorAll("[data-testid='budget-payslip-amount']")[0].PlannedText().ShouldBe(MoneyFormat.Rand(35_500m));
            categoryOpen.QuerySelectorAll("[data-testid='budget-payslip-row']").ShouldBeEmpty();
        }

        void ItShouldOpenItToItsGroups()
        {
            payslipOpen.ByTestId("budget-payslip-toggle").GetAttribute("aria-expanded").ShouldBe("true");
            payslipOpen.QuerySelectorAll("[data-testid='budget-payslip-heading']").Select(row => row.QuerySelector("th")!.TextContent.Trim())
                .ShouldBe(["Earnings", "Company contributions", "Deductions before tax", "Tax", "Deductions after tax"]);
            payslipOpen.QuerySelectorAll("[data-testid='budget-payslip-row']").ShouldNotBeEmpty();
        }
    }

    [Test]
    public async Task TheLinePanelOffersThePayslipsAndTheirKinds()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        IHtmlDocument panel = await (await client.HtmxAsync(HttpMethod.Get, $"/budgets/{setUp.Year}/categories/{setUp.Category}/lines/new")).DocumentAsync();

        IElement payslip = panel.ByTestId("line-payslip");
        IElement kind = panel.ByTestId("line-payslip-kind");

        ItShouldOfferNoPayslipFirstThenEachPayslipWithItsOwner();
        ItShouldOfferEveryKind();

        void ItShouldOfferNoPayslipFirstThenEachPayslipWithItsOwner() => payslip.QuerySelectorAll("option").Select(o => o.TextContent.Trim()).ShouldBe(
            ["Not in a payslip", $"Main job ({setUp.Anna.DisplayName})"]);

        void ItShouldOfferEveryKind() => kind.QuerySelectorAll("option").Select(o => o.GetAttribute("value")).ShouldBe(
            ["", "Earning", "CompanyContribution", "DeductionBeforeTax", "Tax", "DeductionAfterTax"]);
    }

    [Test]
    public async Task ABudgetWithoutPayslipsOffersNoPayslipChoice()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto home = await AddCategoryAsync(client, year, "Home");

        IHtmlDocument panel = await (await client.HtmxAsync(HttpMethod.Get, $"/budgets/{year}/categories/{home.Id}/lines/new")).DocumentAsync();

        panel.FindByTestId("line-payslip").ShouldBeNull();
    }

    [Test]
    public async Task AMemberPutsALineInAPayslipWithItsKind()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        HttpResponseMessage added = await client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setUp.Year}/lines",
            [
                new("categoryId", setUp.Category.ToString()), new("name", "Bonus"), new("direction", "income"), new("lineType", "variable"),
                new("payerId", setUp.Anna.Id.Value.ToString()), new("payerPercent", "100"), new("beneficiary", "household"),
                new("payslipId", setUp.Payslip.ToString()), new("payslipKind", "Earning")
            ]);
        BudgetViewDto view = (await client.GetFromJsonAsync<BudgetViewDto>($"/api/budgets/{setUp.Year}/views/members/{setUp.Anna.Id.Value}", Json, Cancellation))!;
        ViewPayslipLineDto bonus = view.Payslips.Single().Lines.Single(l => l.Line.Name == "Bonus");

        added.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        bonus.Kind.ShouldBe("Earning");
    }

    [Test]
    public async Task APayslipLineNeedsItsKind()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        HttpResponseMessage refused = await client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{setUp.Year}/lines",
            [
                new("categoryId", setUp.Category.ToString()), new("name", "Bonus"), new("direction", "income"), new("lineType", "variable"),
                new("payerId", setUp.Anna.Id.Value.ToString()), new("payerPercent", "100"), new("beneficiary", "household"),
                new("payslipId", setUp.Payslip.ToString()), new("payslipKind", string.Empty)
            ]);
        IHtmlDocument form = await refused.DocumentAsync();

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("error-line-payslip-kind").TextContent.Trim().ShouldBe("Choose what the line is on the payslip.");
        form.ByTestId("line-payslip").QuerySelectorAll("option").Single(o => o.HasAttribute("selected")).GetAttribute("value").ShouldBe(setUp.Payslip.ToString());
    }

    [Test]
    public async Task APayslipLineStaysInItsPayslip()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);
        (await client.PostAsJsonAsync(
            $"/api/budgets/{setUp.Year}/payslips", new CreatePayslipRequest(setUp.Anna.Id.Value, "Side job", setUp.Category), Cancellation))
            .EnsureSuccessStatusCode();

        IHtmlDocument panel = await (await client.HtmxAsync(HttpMethod.Get, $"/budgets/{setUp.Year}/lines/{setUp.Salary}/edit")).DocumentAsync();

        IElement payslip = panel.ByTestId("line-payslip");
        payslip.QuerySelectorAll("option").Select(o => o.GetAttribute("value")).ShouldBe([setUp.Payslip.ToString()]);
        panel.DocumentElement.TextContent.ShouldNotContain("can move to another payslip");
        panel.DocumentElement.TextContent.ShouldContain("remove the line and add it again");
        panel.ByTestId("line-payslip-kind").QuerySelectorAll("option").Single(o => o.HasAttribute("selected")).GetAttribute("value").ShouldBe("Earning");
    }

    private static IElement Row(IElement grid, string kind) =>
        grid.QuerySelectorAll("[data-testid='budget-payslip-row']").First(row => row.GetAttribute("data-kind") == kind);

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name), Cancellation);
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation))!;
    }

    // A year with Anna's payslip "Main job": salary R50 000, company pension R4 000, retirement R5 000 before tax, tax
    // R8 500 and medical aid R1 000 after tax, every month from January: taxable income R49 000, net pay R35 500
    private async Task<Household> SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client)
    {
        int year = TestYears.Next();
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User anna = await NewMemberAsync(factory, "Anna");
        CategoryDto payslips = await AddCategoryAsync(client, year, "Payslips");
        HttpResponseMessage created = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payslips", new CreatePayslipRequest(anna.Id.Value, "Main job", payslips.Id), Cancellation);
        PayslipDto payslip = (await created.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation))!;

        async Task<Guid> Line(string name, LineDirection direction, PayslipKind kind, decimal amount)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/lines", new AddLineRequest(
                payslips.Id, name, direction, LineType.Fixed, null, null, PayslipId: payslip.Id, PayslipKind: kind), Cancellation);
            response.EnsureSuccessStatusCode();
            Guid id = (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation))!.Id;
            (await client.PostAsJsonAsync(
                $"/api/budgets/{year}/commits", new CommitRequest(1, [new LineAmountDto(id, amount)]), Cancellation)).EnsureSuccessStatusCode();
            return id;
        }

        Guid salary = await Line("Salary", LineDirection.Income, PayslipKind.Earning, 50_000);
        await Line("Company pension", LineDirection.Income, PayslipKind.CompanyContribution, 4_000);
        await Line("Retirement", LineDirection.Expense, PayslipKind.DeductionBeforeTax, 5_000);
        await Line("PAYE", LineDirection.Expense, PayslipKind.Tax, 8_500);
        await Line("Medical aid", LineDirection.Expense, PayslipKind.DeductionAfterTax, 1_000);

        return new Household(year, anna, payslips.Id, payslip.Id, salary);
    }

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory, string name) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"{name} {Guid.NewGuid():N}");

    private sealed record Household(int Year, User Anna, Guid Category, Guid Payslip, Guid Salary);
}
