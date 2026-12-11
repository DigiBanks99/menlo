using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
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
/// The month table on the budget page, against a real PostgreSQL database, with payments created through the
/// persistence seam and the current month pinned to May: a month in the strip opens its table in place of the grid,
/// with each line's judgement and short text, then its categories and the net.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetMonthTablePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMonthInTheStripOpensItsTableInPlaceOfTheGrid()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, Guid water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m));
        await RecordAsync(factory, year, member, 5, (water, null, 700m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month=5&open=all", Cancellation)).DocumentAsync();
        IElement row = Row(page, "budget-month-line", "Water");

        ItShouldShowTheTableAndNotTheGrid();
        ItShouldNameTheMonthAndItsState();
        ItShouldShowTheLinesPlanActualAndVariance();
        ItShouldJudgeTheLineInWordsAndOnItsBand();
        ItShouldShowTheCategoryAndTheNet();
        ItShouldNotHaveTheBandLegendInTheTable();

        void ItShouldShowTheTableAndNotTheGrid()
        {
            page.FindByTestId("budget-month-table").ShouldNotBeNull();
            page.FindByTestId("budget-grid").ShouldBeNull();
        }

        void ItShouldNameTheMonthAndItsState()
        {
            page.ByTestId("budget-month-table-title").TextContent.Trim().ShouldBe($"May {year}");
            page.ByTestId("budget-month-table").TextContent.ShouldContain("This month");
        }

        void ItShouldShowTheLinesPlanActualAndVariance()
        {
            row.ByTestId("budget-month-planned").TextContent.Trim().ShouldBe("R\u00a0300.00");
            Plain(row.ByTestId("budget-month-actual").TextContent).ShouldContain("700.00");
            row.ByTestId("budget-month-variance").TextContent.Trim().ShouldBe("+R\u00a0400.00");
            row.ByTestId("budget-month-ytd-actual").TextContent.Trim().ShouldBe("R\u00a0700.00");
        }

        void ItShouldJudgeTheLineInWordsAndOnItsBand()
        {
            row.ByTestId("budget-month-actual-amount").GetAttribute("data-band").ShouldBe("worse");
            Plain(row.ByTestId("budget-month-judgement").TextContent).ShouldContain("Worse than planned");
            row.ByTestId("budget-month-text").TextContent.Trim().ShouldBe("R\u00a0400.00 over this month");
        }

        void ItShouldShowTheCategoryAndTheNet()
        {
            Row(page, "budget-month-category", "Home").ByTestId("budget-month-planned").TextContent.Trim().ShouldBe("R\u00a0300.00");
            page.ByTestId("budget-month-net").ByTestId("budget-month-planned").TextContent.Trim().ShouldBe("−R\u00a0300.00");
        }

        void ItShouldNotHaveTheBandLegendInTheTable() => page.ByTestId("budget-month-table").FindByTestId("budget-actuals-legend").ShouldBeNull();
    }

    [Test]
    public async Task AMonthsTableIsGroupedByCategoryAndFoldedUntilACategoryIsOpened()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (Guid home, Guid water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m));
        await RecordAsync(factory, year, member, 5, (water, null, 700m));

        IHtmlDocument folded = await (await client.GetAsync($"/budgets?year={year}&month=5", Cancellation)).DocumentAsync();
        IHtmlDocument opened = await (await client.GetAsync($"/budgets?year={year}&month=5&open={home}", Cancellation)).DocumentAsync();
        IElement group = Row(folded, "budget-month-category", "Home");

        ItShouldShowTheCategoryAsAFoldedGroupRowAndNoLineTypes();
        ItShouldHaveTheSixColumnsAfterTheCategory();
        ItShouldSumTheCategoryAndNotJudgeIt();
        ItShouldOpenTheCategoryWithTheSameLinkAsTheGrid();
        ItShouldShowItsLinesWithTheirTypeWhenOpened();

        void ItShouldShowTheCategoryAsAFoldedGroupRowAndNoLineTypes()
        {
            group.GetAttribute("data-level").ShouldBe("top");
            group.ByTestId("budget-month-toggle").GetAttribute("aria-expanded").ShouldBe("false");
            folded.QuerySelectorAll("[data-testid='budget-month-line']").ShouldBeEmpty();
            folded.ByTestId("budget-month-table").TextContent.ShouldNotContain("Fixed");
        }

        void ItShouldHaveTheSixColumnsAfterTheCategory() =>
            folded.QuerySelectorAll("[data-testid='budget-month-table'] thead th").Select(th => Plain(th.TextContent)).ShouldBe(
                ["Category ↔", "Type", "Planned", "Actual", "Variance", "Year to date (planned / actual)", "How it is doing"]);

        void ItShouldSumTheCategoryAndNotJudgeIt()
        {
            group.ByTestId("budget-month-planned").TextContent.Trim().ShouldBe("R 300.00");
            Plain(group.ByTestId("budget-month-actual").TextContent).ShouldContain("700.00");
            group.ByTestId("budget-month-variance").TextContent.Trim().ShouldBe("+R 400.00");
            Plain(group.ByTestId("budget-month-ytd").TextContent).ShouldBe("R 300.00 / R 700.00");
            group.ByTestId("budget-month-type").TextContent.Trim().ShouldBeEmpty();
            group.ByTestId("budget-month-judgement").TextContent.Trim().ShouldBeEmpty();
        }

        void ItShouldOpenTheCategoryWithTheSameLinkAsTheGrid() =>
            group.ByTestId("budget-month-toggle").GetAttribute("href").ShouldBe($"/budgets?year={year}&month=5&open={home}");

        void ItShouldShowItsLinesWithTheirTypeWhenOpened()
        {
            Row(opened, "budget-month-category", "Home").ByTestId("budget-month-toggle").GetAttribute("aria-expanded").ShouldBe("true");
            IElement water = Row(opened, "budget-month-line", "Water");
            water.ByTestId("budget-month-tag").TextContent.Trim().ShouldBe("Fixed");
            water.ByTestId("budget-month-type").TextContent.Trim().ShouldBe("Fixed");
        }
    }

    [Test]
    [Arguments(5, "month-table__col--now")]
    [Arguments(3, "month-table__col--frozen")]
    [Arguments(7, null)]
    public async Task TheCurrentMonthsPlannedIsFramedAndAFrozenMonthsPlannedAndActualAreGrey(int month, string? expected)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month={month}", Cancellation)).DocumentAsync();
        IElement home = Row(page, "budget-month-category", "Home");

        foreach (string cell in new[] { "budget-month-planned", "budget-month-actual" }.Where(cell => cell == "budget-month-planned" || expected != "month-table__col--now"))
        {
            string[] classes = [.. home.ByTestId(cell).ClassList];
            classes.Where(name => name is "month-table__col--now" or "month-table__col--frozen").ShouldBe(expected is null ? [] : [expected]);
        }
        home.ByTestId("budget-month-actual").ClassList.ShouldNotContain("month-table__col--now");
    }

    [Test]
    public async Task TheNetRowSitsInTheFooterWithItsSignedVariance()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, Guid water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m));
        await RecordAsync(factory, year, member, 5, (water, null, 700m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month=5", Cancellation)).DocumentAsync();
        IElement net = page.ByTestId("budget-month-net");

        net.ParentElement!.LocalName.ShouldBe("tfoot");
        net.ByTestId("budget-month-name").TextContent.Trim().ShouldBe("Net");
        net.ByTestId("budget-month-planned").TextContent.Trim().ShouldBe("−R 300.00");
        Plain(net.ByTestId("budget-month-actual").TextContent).ShouldContain("−R 700.00");
        net.ByTestId("budget-month-variance").TextContent.Trim().ShouldBe("−R 400.00");
    }

    [Test]
    public async Task AMonthWithNothingRecordedShowsThePlanStandingInAndNoText()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, Guid water, _, _) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month=7&open=all", Cancellation)).DocumentAsync();
        IElement row = Row(page, "budget-month-line", "Water");

        row.ByTestId("budget-month-actual-amount").GetAttribute("data-standin").ShouldBe("true");
        row.ByTestId("budget-month-actual-amount").GetAttribute("data-band").ShouldBe("not-known");
        row.FindByTestId("budget-month-text").ShouldBeNull();
        page.ByTestId("budget-month-table").TextContent.ShouldContain("Ahead");
    }

    [Test]
    public async Task AnUnsortedSplitLeavesTheLinesUnjudgedAndSaysSoOnItsCategory()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (Guid home, Guid water, Guid rates, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m), (rates, 800m));
        await RecordAsync(factory, year, member, 3, (water, null, 300m), (null, home, 500m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month=3&open=all", Cancellation)).DocumentAsync();

        Row(page, "budget-month-line", "Rates").FindByTestId("budget-month-actual-none").ShouldNotBeNull();
        Row(page, "budget-month-line", "Rates").ByTestId("budget-month-judgement").TextContent.ShouldContain("Not known yet");
        Plain(Row(page, "budget-month-unsorted", "Unsorted").ByTestId("budget-month-actual").TextContent).ShouldContain("500.00");
    }

    [Test]
    public async Task EachMonthInTheStripLinksToItsTableAndTheOpenOneLinksBack()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);

        IHtmlDocument closed = await (await client.GetAsync($"/budgets?year={year}", Cancellation)).DocumentAsync();
        IHtmlDocument open = await (await client.GetAsync($"/budgets?year={year}&month=2", Cancellation)).DocumentAsync();

        string[] links = [.. closed.QuerySelectorAll("[data-testid='budget-month-link']").Select(a => a.GetAttribute("href")!)];
        links.ShouldBe([.. Enumerable.Range(1, 12).Select(month => $"/budgets?year={year}&month={month}")]);
        closed.ByTestId("budget-month-year").QuerySelector("a").ShouldBeNull();
        closed.FindByTestId("budget-month-table").ShouldBeNull();

        IElement[] openLinks = [.. open.QuerySelectorAll("[data-testid='budget-month-link']")];
        openLinks[1].GetAttribute("aria-expanded").ShouldBe("true");
        openLinks[1].GetAttribute("href").ShouldBe($"/budgets?year={year}");
        openLinks[0].GetAttribute("aria-expanded").ShouldBe("false");
    }

    [Test]
    [Arguments("0")]
    [Arguments("13")]
    [Arguments("May")]
    public async Task AMonthThatIsNotAMonthShowsTheGrid(string month)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month={month}", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-grid").ShouldNotBeNull();
        page.FindByTestId("budget-month-table").ShouldBeNull();
    }

    [Test]
    public async Task AYearWithNoBudgetOffersToCreateItWhateverMonthIsAsked()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&month=5&open=all", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-create-offer").ShouldNotBeNull();
        page.FindByTestId("budget-month-table").ShouldBeNull();
    }

    private static string Plain(string text) => string.Join(' ', text.Replace(' ', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IElement Row(IParentNode page, string testId, string name) =>
        page.QuerySelectorAll($"[data-testid='{testId}']")
            .Single(row => row.ByTestId("budget-month-name").TextContent.Trim() == name);

    private static Task<HttpResponseMessage> CommitAsync(HttpClient client, int year, int fromMonth, params (Guid LineId, decimal Amount)[] changes) =>
        client.PostAsJsonAsync(
            $"/api/budgets/{year}/commits",
            new CommitRequest(fromMonth, [.. changes.Select(c => new LineAmountDto(c.LineId, c.Amount))]),
            Cancellation);

    private static async Task<(Guid Home, Guid Water, Guid Rates, User Member)> SetUpHomeAsync(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");

        return (home.Id, await AddLineAsync(client, year, home.Id, member, "Water"), await AddLineAsync(client, year, home.Id, member, "Rates"), member);
    }

    private static async Task<Guid> AddLineAsync(HttpClient client, int year, Guid category, User payer, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                category,
                name,
                LineDirection.Expense,
                LineType.Fixed,
                [new PayerDto(payer.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull().Id;
    }

    private static async Task RecordAsync(
        PostgresTestWebApplicationFactory factory,
        int year,
        User member,
        int month,
        params (Guid? LineId, Guid? CategoryId, decimal Amount)[] splits)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Menlo.Lib.Budget.Entities.Budget budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(year, month, 14),
            Money.Create(splits.Sum(s => s.Amount), "ZAR").Value,
            member.Id,
            null,
            [
                .. splits.Select(s => new NewPaymentSplit(
                    s.LineId is { } line ? new LineId(line) : null,
                    s.CategoryId is { } category ? new CategoryId(category) : null,
                    Money.Create(s.Amount, "ZAR").Value))
            ])).Value;
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }
}
