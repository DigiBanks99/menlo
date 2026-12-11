using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The budget page's grid and month table in two sections, Income then Expenses, each with its total, and the net under
/// them, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetSectionsPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task TheGridHasIncomeThenExpensesEachWithATotalAndNetIsTheirDifference()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpAsync(factory, client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}", Cancellation)).DocumentAsync();
        IElement[] rows = [.. page.ByTestId("budget-grid").QuerySelectorAll("tbody tr")];
        IElement income = Total(page, "income");
        IElement expenses = Total(page, "expense");
        IElement[] net = [.. page.ByTestId("budget-net-row").QuerySelectorAll("[data-testid='budget-net']")];

        ItShouldListTheHeadingAndTotalRowsInOrder();
        ItShouldGiveTheSectionHeadingsTheirOwnLook();
        ItShouldMakeNetTheIncomeTotalLessTheExpensesTotalInEveryMonthAndTheYear();
        ItShouldShowACategoryRowsRollUpFoldedInEveryMonthAndTheYear();

        void ItShouldListTheHeadingAndTotalRowsInOrder() => rows
            .Where(row => row.GetAttribute("data-testid") is "budget-section-heading" or "budget-section-total")
            .Select(row => $"{row.GetAttribute("data-testid")}:{row.GetAttribute("data-section")}")
            .ShouldBe(["budget-section-heading:income", "budget-section-total:income", "budget-section-heading:expense", "budget-section-total:expense"]);

        void ItShouldGiveTheSectionHeadingsTheirOwnLook()
        {
            IElement[] headings = [.. page.QuerySelectorAll("[data-testid='budget-section-heading']")];
            headings.Select(heading => heading.ByTestId("budget-section-name").TextContent.Trim()).ShouldBe(["Income", "Expenses"]);
            headings.ShouldAllBe(heading => heading.GetAttribute("data-level") == "section");
        }

        void ItShouldMakeNetTheIncomeTotalLessTheExpensesTotalInEveryMonthAndTheYear()
        {
            decimal[] incomeAmounts = Amounts(income);
            decimal[] expenseAmounts = Amounts(expenses);

            incomeAmounts[4].ShouldBe(8000m);
            expenseAmounts[4].ShouldBe(3100m);
            for (int index = 0; index < 13; index++)
            {
                Parse(net[index].TextContent).ShouldBe(incomeAmounts[index] - expenseAmounts[index], $"column {index}");
            }
        }

        void ItShouldShowACategoryRowsRollUpFoldedInEveryMonthAndTheYear()
        {
            IElement home = page.QuerySelectorAll("[data-testid='budget-category-row']").Single(row => row.ByTestId("budget-category-name").TextContent.Trim() == "Home");

            Parse(home.QuerySelectorAll("[data-testid='budget-category-amount']")[4].TextContent).ShouldBe(3100m);
            Parse(home.ByTestId("budget-category-total").TextContent).ShouldBe(3100m * 8);
        }
    }

    [Test]
    public async Task TheMonthTableHasTheSameSectionsTotalsAndNet()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpAsync(factory, client, year);

        IHtmlDocument grid = await (await client.GetAsync($"/budgets?year={year}", Cancellation)).DocumentAsync();
        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month=5&open=all", Cancellation)).DocumentAsync();
        IElement[] rows = [.. page.ByTestId("budget-month-table").QuerySelectorAll("tbody tr")];
        IElement[] net = [.. grid.ByTestId("budget-net-row").QuerySelectorAll("[data-testid='budget-net']")];

        ItShouldHaveTheSectionsInOrderWithTheirTotals();
        ItShouldTotalEachSection();
        ItShouldMakeTheNetEqualTheGridsNetForTheMonth();

        void ItShouldHaveTheSectionsInOrderWithTheirTotals() => rows
            .Where(row => row.GetAttribute("data-level") is "section" or "section-total")
            .Select(row => $"{row.GetAttribute("data-level")}:{row.ByTestId("budget-month-name").TextContent.Trim()}")
            .ShouldBe(["section:Income", "section-total:Income total", "section:Expenses", "section-total:Expenses total"],
                ignoreOrder: false);

        void ItShouldTotalEachSection()
        {
            Parse(page.ByTestId("budget-month-section-total").ByTestId("budget-month-planned").TextContent).ShouldBe(8000m);
            Parse(page.QuerySelectorAll("[data-testid='budget-month-section-total']")[1].ByTestId("budget-month-planned").TextContent).ShouldBe(3100m);
        }

        void ItShouldMakeTheNetEqualTheGridsNetForTheMonth() =>
            Parse(page.ByTestId("budget-month-net").ByTestId("budget-month-planned").TextContent).ShouldBe(Parse(net[4].TextContent));
    }

    private static IElement Total(IHtmlDocument page, string section) =>
        page.QuerySelectorAll("[data-testid='budget-section-total']").Single(row => row.GetAttribute("data-section") == section);

    // The twelve months and the year of a total row
    private static decimal[] Amounts(IElement total) =>
        [.. total.QuerySelectorAll("[data-testid='budget-section-amount']").Select(cell => Parse(cell.PlannedText()))];

    // "R 1 200.00" and "−R 1 200.00" as a number
    private static decimal Parse(string text)
    {
        string plain = new([.. text.Where(c => char.IsDigit(c) || c is '.' or '−' or '-')]);
        return decimal.Parse(plain.Replace('−', '-'), System.Globalization.CultureInfo.InvariantCulture);
    }

    // A year with Pay R8 000 a month, and Home with Water R2 200 and Rates R900 a month, from May
    private static async Task SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Sections Member");

        Guid salary = await AddCategoryAsync(client, year, "Salary", null);
        Guid home = await AddCategoryAsync(client, year, "Home", null);
        Guid water = await AddCategoryAsync(client, year, "Water", home);
        Guid pay = await AddLineAsync(client, year, salary, member, "Pay", LineDirection.Income);
        Guid municipal = await AddLineAsync(client, year, water, member, "Municipal", LineDirection.Expense);
        Guid rates = await AddLineAsync(client, year, water, member, "Rates", LineDirection.Expense);

        (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(5, [new LineAmountDto(pay, 8000m), new LineAmountDto(municipal, 2200m), new LineAmountDto(rates, 900m)]),
            Cancellation)).EnsureSuccessStatusCode();
    }

    private static async Task<Guid> AddCategoryAsync(HttpClient client, int year, string name, Guid? parent)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name, parent), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull().Id;
    }

    private static async Task<Guid> AddLineAsync(HttpClient client, int year, Guid category, User payer, string name, LineDirection direction)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(category, name, direction, LineType.Fixed, [new PayerDto(payer.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull().Id;
    }
}
