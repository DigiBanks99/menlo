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
using System.Text.RegularExpressions;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// Unsorted payments in the budget page's views, against a real PostgreSQL database with the current month pinned to May:
/// a view's year grid and month table count what its members paid or received, as the view's totals do, and a rental
/// unit's none.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed partial class BudgetViewUnsortedPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    // What each view counts in February. Anna pays no line, so only what Anna paid on Extra itself is in Anna's view.
    [Test]
    [Arguments("anna", "R 1 500.00", "R 700.00", "R 800.00", 800)]
    [Arguments("ben", "R 60.00", "R 90.00", "\u2212R 30.00", -30)]
    [Arguments("household", "R 1 560.00", "R 790.00", "R 770.00", 770)]
    public async Task AViewsGridCountsTheUnsortedPaymentsOfItsMembers(string view, string income, string expenses, string net, int netActual)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        string? member = view switch { "anna" => $"{setup.Anna.Id.Value}", "ben" => $"{setup.Ben.Id.Value}", _ => null };

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&view={member ?? "household"}&open=all", Cancellation)).DocumentAsync();
        BudgetViewDto read = (await client.GetFromJsonAsync<BudgetViewDto>(
            $"/api/budgets/{year}/views/{(member is null ? "household" : $"members/{member}")}", Json, Cancellation)).ShouldNotBeNull();

        page.ShouldSatisfyAllConditions(
            // Side work and its subcategory Extra, in the income section and then in the expenses section
            () => Actuals(page, "budget-category-row", 2).ShouldBe([income, income, expenses, expenses]),
            () => Actuals(page, "budget-section-total", 2).ShouldBe([income, expenses]),
            () => ActualIn(page.QuerySelectorAll("tfoot tr").Last().Children[2]).ShouldBe(net),
            () => read.Totals.NetActual[1].ShouldBe(netActual),
            () => page.QuerySelectorAll("[data-testid='budget-unsorted-row']").ShouldBeEmpty());
    }

    [Test]
    public async Task AnUnsortedSplitTurnsOffTheStandInsOfItsCategorysLinesInEveryView()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);

        foreach (string view in new[] { $"{setup.Ben.Id.Value}", "household", $"rental:{setup.Unit.Id}" })
        {
            IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&view={view}&open=all", Cancellation)).DocumentAsync();

            // February has unsorted payments; in January the plan stands in
            IElement[] lines = [.. page.QuerySelectorAll("[data-testid='budget-line-row']")];
            lines.ShouldNotBeEmpty();
            lines.ShouldAllBe(line => line.Children[2].QuerySelector("[data-band]") == null);
            lines.ShouldAllBe(line => line.Children[1].QuerySelector("[data-band]") != null);
        }
    }

    [Test]
    public async Task ARentalUnitsGridCountsNoUnsortedPayment()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&view=rental:{setup.Unit.Id}&open=all", Cancellation)).DocumentAsync();

        page.ShouldSatisfyAllConditions(
            () => page.QuerySelectorAll("[data-testid='budget-line-row']").Length.ShouldBe(1),
            () => Actuals(page, "budget-category-row", 2).ShouldAllBe(actual => actual == null),
            () => Actuals(page, "budget-section-total", 2).ShouldAllBe(actual => actual == null),
            () => ActualIn(page.QuerySelectorAll("tfoot tr").Last().Children[2]).ShouldBeNull(),
            () => ActualIn(page.QuerySelectorAll("tfoot tr").Last().Children[1]).ShouldBe("R 500.00"));
    }

    // What each view's month table counts in February, and from January, when the plan stands in on Ben's lines
    [Test]
    [Arguments("anna", "R 1 500.00", "R 700.00", "R 800.00", "R 1 500.00", "R 700.00", "R 800.00")]
    [Arguments("ben", "R 60.00", "R 90.00", "\u2212R 30.00", "R 2 560.00", "R 390.00", "R 2 170.00")]
    [Arguments("household", "R 1 560.00", "R 790.00", "R 770.00", "R 4 060.00", "R 1 090.00", "R 2 970.00")]
    public async Task AViewsMonthTableCountsTheUnsortedPaymentsItsYearGridCounts(
        string view, string income, string expenses, string net, string incomeToDate, string expensesToDate, string netToDate)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        string shown = view switch { "anna" => $"{setup.Anna.Id.Value}", "ben" => $"{setup.Ben.Id.Value}", _ => view };

        string[] rows = await MonthRowsAsync(client, $"/budgets?year={year}&month=2&view={shown}&open=all");
        string[] incomeRows = [.. rows.TakeWhile(row => row != "Expenses")];
        string[] expenseRows = [.. rows.SkipWhile(row => row != "Expenses")];

        foreach (string name in new[] { "Side work", "Extra", "Income total" })
        {
            ItShouldCount(incomeRows, name, income, incomeToDate);
        }

        foreach (string name in new[] { "Side work", "Extra", "Expenses total" })
        {
            ItShouldCount(expenseRows, name, expenses, expensesToDate);
        }

        ItShouldCount(expenseRows, "Net", net, netToDate);
        rows.ShouldNotContain(row => row.StartsWith("Unsorted", StringComparison.Ordinal));

        static void ItShouldCount(string[] section, string name, string amount, string toDate) =>
            section.Single(row => row.StartsWith(name, StringComparison.Ordinal)).ShouldSatisfyAllConditions(
                row => row.ShouldContain($": {amount}"),
                row => row.ShouldContain($"/ {toDate}"));
    }

    [Test]
    public async Task ARentalUnitsMonthTableCountsNoUnsortedPayment()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);

        string[] rows = await MonthRowsAsync(client, $"/budgets?year={year}&month=2&view=rental:{setup.Unit.Id}&open=all");

        rows.Single(row => row.StartsWith("Net", StringComparison.Ordinal)).ShouldSatisfyAllConditions(
            row => row.ShouldContain(": R 0.00"),
            row => row.ShouldContain("/ R 500.00"));
    }

    private static async Task<string[]> MonthRowsAsync(HttpClient client, string url)
    {
        IHtmlDocument page = await (await client.GetAsync(url, Cancellation)).DocumentAsync();
        return [.. page.QuerySelectorAll("tbody tr, tfoot tr").Select(row => Plain(row.TextContent))];
    }

    private static string?[] Actuals(IHtmlDocument page, string testId, int month) =>
        [.. page.QuerySelectorAll($"[data-testid='{testId}']").Select(row => ActualIn(row.Children[month]))];

    // A cell reads "R 300.00Actual R 200.00", or gives its actual in its title
    private static string? ActualIn(IElement cell)
    {
        string text = Plain($"{cell.TextContent} {cell.GetAttribute("title")}");
        int at = text.IndexOf("Actual ", StringComparison.Ordinal);
        return at < 0 ? null : AmountText().Match(text[(at + "Actual ".Length)..]).Value;
    }

    [GeneratedRegex(@"^\u2212?R [\d ]+\.\d\d")]
    private static partial Regex AmountText();

    // Side work holds Extra, whose lines Ben pays: Sales R2 000 and Stock R300 from January, and a rental unit's R500 of
    // utility recovery. In February both members pay and receive on Extra itself, not on its lines
    private static async Task<Setup> SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto top = await AddCategoryAsync(client, year, new AddCategoryRequest("Side work"));
        CategoryDto extra = await AddCategoryAsync(client, year, new AddCategoryRequest("Extra", top.Id));
        User anna = await NewMemberAsync(factory, "Anna");
        User ben = await NewMemberAsync(factory, "Ben");
        HttpResponseMessage added = await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest($"Garden flat {Guid.NewGuid():N}"[..20]), Cancellation);
        RentalUnitDto unit = (await added.Content.ReadFromJsonAsync<RentalUnitDto>(Json, Cancellation)).ShouldNotBeNull();
        Guid sales = await AddLineAsync(client, year, extra.Id, ben, "Sales", LineDirection.Income);
        Guid stock = await AddLineAsync(client, year, extra.Id, ben, "Stock", LineDirection.Expense);
        Guid recovery = await AddLineAsync(client, year, extra.Id, ben, "Utility recovery", LineDirection.Income, unit.Id);
        await PlanAsync(factory, year, (sales, 2_000m), (stock, 300m), (recovery, 500m));
        await RecordUnsortedAsync(factory, year, anna, 2, PaymentKind.IncomePayment, extra.Id, 1_500m);
        await RecordUnsortedAsync(factory, year, anna, 2, PaymentKind.ExpensePayment, extra.Id, 700m);
        await RecordUnsortedAsync(factory, year, ben, 2, PaymentKind.IncomePayment, extra.Id, 60m);
        await RecordUnsortedAsync(factory, year, ben, 2, PaymentKind.ExpensePayment, extra.Id, 90m);
        return new Setup(anna, ben, unit);
    }

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory, string name) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: $"{name} {Guid.NewGuid():N}");

    private sealed record Setup(User Anna, User Ben, RentalUnitDto Unit);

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

    private static async Task<Guid> AddLineAsync(HttpClient client, int year, Guid category, User payer, string name, LineDirection direction, Guid? rentalUnit = null)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                category,
                name,
                direction,
                LineType.Fixed,
                [new PayerDto(payer.Id.Value, 100)],
                new BeneficiaryDto(Household: true),
                RentalUnitId: rentalUnit),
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
