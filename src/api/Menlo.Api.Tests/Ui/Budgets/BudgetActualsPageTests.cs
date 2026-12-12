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
/// The actuals in the budget page's grid, against a real PostgreSQL database, with payments created through the
/// persistence seam and the current month pinned to May: each month's actual under its planned amount, on a band in
/// its variance colour, with the plan standing in where nothing is recorded, and a legend above the grid.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetActualsPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AMonthsActualShowsUnderItsPlannedAmountOnItsVarianceBand()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (Guid home, Guid water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m));
        await RecordAsync(factory, year, member, 3, (water, null, 600m));
        await RecordAsync(factory, year, member, 5, (water, null, 400m));

        IElement[] cells = await WaterCellsAsync(client, year);

        ItShouldShowARecordedActualOnItsBand();
        ItShouldShowTheCurrentMonthsBandOnlyWhenItIsCertain();
        ItShouldStyleThePlanStandingInAndLeaveItUnjudged();
        ItShouldNameTheBandForAScreenReader();
        ItShouldKeepThePlannedAmountOnTop();

        void ItShouldShowARecordedActualOnItsBand()
        {
            IElement actual = cells[2].ByTestId("budget-actual");
            actual.GetAttribute("data-band").ShouldBe("well-worse");
            actual.GetAttribute("data-standin").ShouldBe("false");
            Plain(actual.TextContent).ShouldContain("600.00");
        }

        void ItShouldShowTheCurrentMonthsBandOnlyWhenItIsCertain() =>
            cells[4].ByTestId("budget-actual").GetAttribute("data-band").ShouldBe("worse");

        void ItShouldStyleThePlanStandingInAndLeaveItUnjudged()
        {
            IElement standIn = cells[3].ByTestId("budget-actual");
            standIn.GetAttribute("data-standin").ShouldBe("true");
            standIn.GetAttribute("data-band").ShouldBe("not-known");
            Plain(standIn.TextContent).ShouldContain("Stand-in");
        }

        void ItShouldNameTheBandForAScreenReader() =>
            Plain(cells[2].ByTestId("budget-actual").TextContent).ShouldContain("Well worse than planned");

        void ItShouldKeepThePlannedAmountOnTop()
        {
            cells[2].PlannedText().ShouldStartWith("R\u00a00.00");
            cells[4].PlannedText().ShouldStartWith("R\u00a0300.00");
        }

        home.ShouldNotBe(Guid.Empty);
    }

    [Test]
    public async Task AMonthUnderAnUnsortedSplitShowsNoActualOnALineWithNothingRecorded()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (Guid home, Guid water, Guid rates, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m), (rates, 800m));
        await RecordAsync(factory, year, member, 6, (null, home, 1100m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();
        IElement[] ratesCells = [.. LineRow(page, "Rates").QuerySelectorAll("[data-testid='budget-line-amount']")];

        ratesCells[5].FindByTestId("budget-actual").ShouldBeNull();
        ratesCells[4].ByTestId("budget-actual").GetAttribute("data-standin").ShouldBe("true");
        ratesCells[6].ByTestId("budget-actual").GetAttribute("data-standin").ShouldBe("true");
    }

    [Test]
    public async Task AKeyLineAboveTheGridExplainsPlannedActualAndTheBands()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        await SetUpHomeAsync(factory, client, year);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();

        IElement key = page.ByTestId("budget-key-line");
        key.TextContent.ShouldContain("Top: planned");
        key.TextContent.ShouldContain("Below: actual");
        key.QuerySelectorAll("[data-testid='budget-key-line-chip']").Select(e => e.TextContent.Trim()).ShouldBe(
            ["on plan", "worse", "15%+ worse", "better"]);
        key.QuerySelectorAll("abbr").Select(e => e.TextContent.Trim()).ShouldBe([.. BudgetLayerKey.Entries.Select(entry => entry.Letter)]);
        key.TextContent.ShouldContain("More in the");
    }

    [Test]
    public async Task AGridWithNoLinesShowsNoLegend()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-key-line").ShouldBeNull();
    }

    [Test]
    public async Task AnUnsortedRowUnderACategoryShowsWhatIsUnsortedAndCountsInTheCategoryRow()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (Guid home, Guid water, Guid rates, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 300m), (rates, 800m));
        await RecordAsync(factory, year, member, 5, (water, null, 400m));
        await RecordAsync(factory, year, member, 6, (null, home, 1100m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();

        IElement unsorted = page.ByTestId("budget-unsorted-row");
        IElement[] unsortedCells = [.. unsorted.QuerySelectorAll("[data-testid='budget-unsorted-amount']")];
        IElement[] categoryCells = [.. page.ByTestId("budget-category-row").NextElementSibling!.ParentElement!
            .QuerySelectorAll("[data-testid='budget-category-row'] [data-testid='budget-category-amount']")];

        ItShouldSitUnderTheLinesOfItsCategory();
        ItShouldShowTheUnsortedAmountInItsMonthOnly();
        ItShouldCountTheLinesAndTheUnsortedAmountInTheCategoryRow();

        void ItShouldSitUnderTheLinesOfItsCategory()
        {
            Plain(unsorted.ByTestId("budget-unsorted-name").TextContent).ShouldBe("Unsorted");
            unsorted.PreviousElementSibling!.GetAttribute("data-testid").ShouldBe("budget-line-row");
        }

        void ItShouldShowTheUnsortedAmountInItsMonthOnly()
        {
            Digits(unsortedCells[5].TextContent).ShouldBe("R1100.00");
            unsortedCells.Where((_, index) => index != 5).ShouldAllBe(cell => cell.TextContent.Trim() == string.Empty);
        }

        void ItShouldCountTheLinesAndTheUnsortedAmountInTheCategoryRow()
        {
            // The row shows the plan of everything under it; what was recorded is in its title
            Digits(categoryCells[4].PlannedText()).ShouldBe("R1100.00");
            Digits(categoryCells[4].GetAttribute("title")!).ShouldBe("ActualR1200.00");
            Digits(categoryCells[5].PlannedText()).ShouldBe("R1100.00");
            Digits(categoryCells[5].GetAttribute("title")!).ShouldBe("ActualR1100.00");
        }
    }

    [Test]
    public async Task ACategoryWithNoUnsortedSplitHasNoUnsortedRow()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, Guid water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await RecordAsync(factory, year, member, 3, (water, null, 600m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-unsorted-row").ShouldBeNull();
    }

    [Test]
    public async Task TheGridMarksFrozenMonthsTheCurrentMonthAndTheYearColumnAndShowsRand()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, Guid water, _, User member) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 5, (water, 6000m));
        await RecordAsync(factory, year, member, 3, (water, null, 604.99m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();
        IElement[] heads = [.. page.QuerySelectorAll("[data-testid='budget-grid-month']")];
        IElement[] cells = [.. LineRow(page, "Water").QuerySelectorAll("[data-testid='budget-line-amount']")];

        ItShouldGiveFrozenMonthsTheFrozenClassAndLabel();
        ItShouldGiveTheCurrentMonthTheNowClassAndLabel();
        ItShouldLeaveLaterMonthsUnmarked();
        ItShouldGiveTheYearColumnItsOwnClass();
        ItShouldCarryTheVarianceBandAsAClass();
        ItShouldShowAmountsAsRandWithCents();
        ItShouldSetTheNetRowApart();

        void ItShouldGiveFrozenMonthsTheFrozenClassAndLabel()
        {
            foreach (int month in new[] { 0, 2 })
            {
                heads[month].ClassList.ShouldContain("budget-grid__col--frozen");
                Plain(heads[month].QuerySelector("[data-testid='budget-grid-state']")!.TextContent).ToUpperInvariant().ShouldBe("FROZEN");
                cells[month].ClassList.ShouldContain("budget-grid__col--frozen");
            }
        }

        void ItShouldGiveTheCurrentMonthTheNowClassAndLabel()
        {
            heads[4].ClassList.ShouldContain("budget-grid__col--now");
            Plain(heads[4].QuerySelector("[data-testid='budget-grid-state']")!.TextContent).ToUpperInvariant().ShouldBe("NOW");
            cells[4].ClassList.ShouldContain("budget-grid__col--now");
        }

        void ItShouldLeaveLaterMonthsUnmarked()
        {
            heads[5].ClassList.ShouldNotContain("budget-grid__col--frozen");
            heads[5].ClassList.ShouldNotContain("budget-grid__col--now");
            heads[5].QuerySelector("[data-testid='budget-grid-state']").ShouldBeNull();
        }

        void ItShouldGiveTheYearColumnItsOwnClass() =>
            LineRow(page, "Water").ByTestId("budget-line-total").ClassList.ShouldContain("budget-grid__col--year");

        void ItShouldCarryTheVarianceBandAsAClass() =>
            cells[2].ByTestId("budget-actual").ClassList.ShouldContain("budget-actual--well-worse");

        void ItShouldShowAmountsAsRandWithCents()
        {
            Plain(cells[5].PlannedText()).ShouldStartWith("R 6 000.00");
            Plain(cells[2].ByTestId("budget-actual").TextContent).ShouldContain("R 604.99");
        }

        void ItShouldSetTheNetRowApart() =>
            Plain(page.ByTestId("budget-net-row").QuerySelectorAll("[data-testid='budget-net']")[5].TextContent).ShouldContain("−R 6 000.00");
    }

    [Test]
    public async Task AFormsAmountFieldKeepsAPlainNumberSoPostingStillParses()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (_, Guid water, _, _) = await SetUpHomeAsync(factory, client, year);
        await CommitAsync(client, year, 6, (water, 6000m));

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();

        page.QuerySelectorAll("[data-testid='budget-line-amount']").ShouldNotBeEmpty();
        page.QuerySelectorAll("input[type='text'], input[type='number']")
            .Select(input => input.GetAttribute("value") ?? string.Empty)
            .ShouldAllBe(value => !value.Contains('R'));
    }

    private static string Digits(string text) => Plain(text).Replace(" ", string.Empty);

    private static string Plain(string text) => string.Join(' ', text.Replace(' ', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IElement LineRow(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-line-row']")
            .Single(row => row.ByTestId("budget-line-name").TextContent.Trim() == name);

    private static async Task<IElement[]> WaterCellsAsync(HttpClient client, int year)
    {
        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={year}&open=all", Cancellation)).DocumentAsync();
        return [.. LineRow(page, "Water").QuerySelectorAll("[data-testid='budget-line-amount']")];
    }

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
