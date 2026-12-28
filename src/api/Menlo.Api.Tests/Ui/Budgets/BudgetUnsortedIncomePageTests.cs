using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Ui.Budgets;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// Unsorted payments on the budget page and in the plan, against a real PostgreSQL database with the current month pinned
/// to May: income counts in the income section and expenses in the expenses section, each once.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetUnsortedIncomePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task UnsortedIncomeCountsInTheIncomeSectionOfTheYearGrid()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpAsync(factory, client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();

        // February: R1 500 of income and R200 of expenses are unsorted on Extra, which holds a line of each kind
        Cells(page, "budget-unsorted-row", 2).ShouldBe(["R 1 500.00", "R 200.00"]);
        Titles(page, "budget-category-row", 2).ShouldBe(["Actual R 1 500.00", "Actual R 1 500.00", "Actual R 200.00", "Actual R 200.00"]);
        Cells(page, "budget-section-total", 2).ShouldBe(["R 2 000.00Actual R 1 500.00", "R 300.00Actual R 200.00"]);
        Plain(page.QuerySelectorAll("tfoot tr").Last().Children[2].TextContent).ShouldContain("Actual R 1 300.00");
    }

    [Test]
    [Arguments(2, "R 1 500.00", "R 200.00", "R 1 300.00", "R 3 500.00", "R 500.00", "R 3 000.00")]
    [Arguments(3, "R 2 000.00", "R 300.00", "R 1 700.00", "R 5 500.00", "R 800.00", "R 4 700.00")]
    public async Task TheMonthTableCountsUnsortedPaymentsOnceByTheirKindInTheMonthAndToDate(
        int month, string income, string expenses, string net, string incomeToDate, string expensesToDate, string netToDate)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpAsync(factory, client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month={month}&open=all", Cancellation)).DocumentAsync();

        // The top-level category, its subcategory and the section's total: each the same amounts, counted once
        string[] rows = [.. page.QuerySelectorAll("tbody tr, tfoot tr").Select(row => Plain(row.TextContent))];
        string[] incomeRows = [.. rows.SkipWhile(row => row != "Income").Skip(1).TakeWhile(row => row != "Expenses")];
        string[] expenseRows = [.. rows.SkipWhile(row => row != "Expenses").Skip(1)];

        foreach (string name in new[] { "Side work", "Extra", "Income total" })
        {
            incomeRows.Single(row => row.StartsWith(name, StringComparison.Ordinal)).ShouldSatisfyAllConditions(
                row => row.ShouldContain($": {income}"),
                row => row.ShouldContain($"/ {incomeToDate}"));
        }

        foreach (string name in new[] { "Side work", "Extra", "Expenses total" })
        {
            expenseRows.Single(row => row.StartsWith(name, StringComparison.Ordinal)).ShouldSatisfyAllConditions(
                row => row.ShouldContain($": {expenses}"),
                row => row.ShouldContain($"/ {expensesToDate}"));
        }

        expenseRows.Single(row => row.StartsWith("Net", StringComparison.Ordinal)).ShouldSatisfyAllConditions(
            row => row.ShouldContain($": {net}"),
            row => row.ShouldContain($"/ {netToDate}"));
        incomeRows.Count(row => row.StartsWith("Unsorted", StringComparison.Ordinal)).ShouldBe(month == 2 ? 1 : 0);
        expenseRows.Count(row => row.StartsWith("Unsorted", StringComparison.Ordinal)).ShouldBe(month == 2 ? 1 : 0);
    }

    [Test]
    public async Task ThePlanGivesTheUnsortedIncomeBesideTheSumOfBothKinds()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpAsync(factory, client, year);

        PlanDto plan = (await client.GetFromJsonAsync<PlanDto>($"/api/budgets/{year}/plan", Json, Cancellation)).ShouldNotBeNull();

        PlanCategoryDto extra = plan.Categories.Single(category => category.Name == "Extra");
        extra.Unsorted.ShouldNotBeNull()[1].ShouldBe(1_700m);
        extra.UnsortedIncome.ShouldNotBeNull()[1].ShouldBe(1_500m);
        extra.UnsortedIncome.Where((_, index) => index != 1).ShouldAllBe(amount => amount == null);
        plan.Categories.Single(category => category.Name == "Side work").UnsortedIncome.ShouldBeNull();
    }

    private static string[] Cells(IHtmlDocument page, string testId, int month) =>
        [.. page.QuerySelectorAll($"[data-testid='{testId}']").Select(row => Plain(row.Children[month].TextContent))];

    private static string[] Titles(IHtmlDocument page, string testId, int month) =>
        [.. page.QuerySelectorAll($"[data-testid='{testId}']").Select(row => Plain(row.Children[month].GetAttribute("title") ?? string.Empty))];

    // Side work holds Extra, which plans R2 000 of income and R300 of expenses from January. In February both kinds
    // are paid on Extra itself, not on its lines
    private static async Task SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto top = await AddCategoryAsync(client, year, new AddCategoryRequest("Side work"));
        CategoryDto extra = await AddCategoryAsync(client, year, new AddCategoryRequest("Extra", top.Id));
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");
        Guid sales = await AddLineAsync(client, year, extra.Id, member, "Sales", LineDirection.Income);
        Guid stock = await AddLineAsync(client, year, extra.Id, member, "Stock", LineDirection.Expense);
        await PlanAsync(factory, year, (sales, 2_000m), (stock, 300m));
        await RecordUnsortedAsync(factory, year, member, 2, PaymentKind.IncomePayment, extra.Id, 1_500m);
        await RecordUnsortedAsync(factory, year, member, 2, PaymentKind.ExpensePayment, extra.Id, 200m);
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, AddCategoryRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task PlanAsync(PostgresTestWebApplicationFactory factory, int year, params (Guid LineId, decimal Amount)[] amounts)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        budget.Commit(1, [.. amounts.Select(a => new LineAmount(new LineId(a.LineId), Money.Create(a.Amount, "ZAR").Value))], new DateOnly(year, 1, 1)).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Cancellation);
    }

    private static string Plain(string text) => string.Join(' ', text.Replace('\u00a0', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static async Task<Guid> AddLineAsync(HttpClient client, int year, Guid category, User payer, string name, LineDirection direction)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                category,
                name,
                direction,
                LineType.Fixed,
                [new PayerDto(payer.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull().Id;
    }

    private static async Task RecordUnsortedAsync(
        PostgresTestWebApplicationFactory factory,
        int year,
        User member,
        int month,
        PaymentKind kind,
        Guid category,
        decimal amount)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        Payment payment = Payment.Record(budget, new NewPayment(
            kind,
            new DateOnly(year, month, 14),
            Money.Create(amount, "ZAR").Value,
            member.Id,
            null,
            [new NewPaymentSplit(null, new CategoryId(category), Money.Create(amount, "ZAR").Value)])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }
}
