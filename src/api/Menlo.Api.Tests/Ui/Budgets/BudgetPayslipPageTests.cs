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
    public async Task AMembersViewShowsTheirPayslipWithTaxableIncomeAndNetPay()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        IHtmlDocument document = await (await client.GetAsync($"/budgets?year={setUp.Year}&view={setUp.Anna.Id.Value}&open=all", Cancellation)).DocumentAsync();
        IElement payslip = document.ByTestId("budget-payslip");

        ItShouldNameThePayslip();
        ItShouldGroupTheLinesByKindInTheOrderAPayslipReads();
        ItShouldShowTheRequirementsTaxableIncomeAndNetPay();
        ItShouldShowEachLinesYear();

        void ItShouldNameThePayslip() => payslip.ByTestId("budget-payslip-name").TextContent.Trim().ShouldBe("Main job");

        void ItShouldGroupTheLinesByKindInTheOrderAPayslipReads() =>
            payslip.QuerySelectorAll("[data-testid='budget-payslip-row']").Select(row => row.GetAttribute("data-kind")).ShouldBe(
                ["earning", "companyContribution", "deductionBeforeTax", "taxable", "tax", "deductionAfterTax", "net"]);

        void ItShouldShowTheRequirementsTaxableIncomeAndNetPay() => payslip.ShouldSatisfyAllConditions(
            p => Row(p, "taxable").QuerySelectorAll("td")[0].TextContent.ShouldBe(MoneyFormat.Number(49_000m)),
            p => Row(p, "net").QuerySelectorAll("td")[0].TextContent.ShouldBe(MoneyFormat.Number(35_500m)),
            p => Row(p, "net").QuerySelectorAll("td")[11].TextContent.ShouldBe(MoneyFormat.Number(35_500m)));

        void ItShouldShowEachLinesYear() => payslip.ShouldSatisfyAllConditions(
            p => Row(p, "earning").ByTestId("budget-payslip-label").TextContent.ShouldBe("Salary"),
            p => Row(p, "earning").ByTestId("budget-payslip-total").TextContent.ShouldBe(MoneyFormat.Number(600_000m)),
            p => Row(p, "net").ByTestId("budget-payslip-total").TextContent.ShouldBe(MoneyFormat.Number(426_000m)));
    }

    [Test]
    public async Task OnlyAMembersViewShowsPayslips()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);
        User ben = await NewMemberAsync(factory, "Ben");

        IHtmlDocument whole = await (await client.GetAsync($"/budgets?year={setUp.Year}&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument household = await (await client.GetAsync($"/budgets?year={setUp.Year}&view=household&open=all", Cancellation)).DocumentAsync();
        IHtmlDocument other = await (await client.GetAsync($"/budgets?year={setUp.Year}&view={ben.Id.Value}&open=all", Cancellation)).DocumentAsync();

        whole.FindByTestId("budget-payslips").ShouldBeNull();
        household.FindByTestId("budget-payslips").ShouldBeNull();
        other.FindByTestId("budget-payslips").ShouldBeNull();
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
    public async Task APayslipLineCanMoveToAnotherPayslipButNotLeave()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Household setUp = await SetUpAsync(factory, client);

        IHtmlDocument panel = await (await client.HtmxAsync(HttpMethod.Get, $"/budgets/{setUp.Year}/lines/{setUp.Salary}/edit")).DocumentAsync();

        IElement payslip = panel.ByTestId("line-payslip");
        payslip.QuerySelectorAll("option").Select(o => o.GetAttribute("value")).ShouldBe([setUp.Payslip.ToString()]);
        panel.ByTestId("line-payslip-kind").QuerySelectorAll("option").Single(o => o.HasAttribute("selected")).GetAttribute("value").ShouldBe("Earning");
    }

    private static IElement Row(IElement payslip, string kind) =>
        payslip.QuerySelectorAll("[data-testid='budget-payslip-row']").First(row => row.GetAttribute("data-kind") == kind);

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
