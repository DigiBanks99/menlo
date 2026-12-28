using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Statements;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Statements;

/// <summary>
/// The planned lines with no payment, against a real PostgreSQL database and with made-up statements.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class PlannedNotFoundPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static TestStatement WholeMonth(StatementHousehold home, string month = "March", int days = 31) =>
        home.Cheque(month, lastDay: days).Row($"02 {month[..3]}", "Own Savings", "500.00");

    private static string[] LinesOf(IHtmlDocument page) =>
        [.. page.QuerySelectorAll("[data-testid='not-found-line']").Select(line => string.Join(' ', line.QuerySelectorAll(".mnl-text").Select(text => text.TextContent.Trim().Replace('\u00a0', ' '))))];

    private static string[] MonthsOf(IHtmlDocument page) =>
        [.. page.QuerySelectorAll("[data-testid='not-found-month'] h2").Select(month => month.TextContent)];

    private static string[] WaitingOf(IHtmlDocument page) =>
        [.. page.QuerySelectorAll("[data-testid='not-found-waiting']").Select(waiting => waiting.TextContent.Trim())];

    [Test]
    public async Task ItListsOnlyTheLinesWhosePlanStandsIn()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid nothing = await home.AddLineAsync(home.Food, "Takeaways", LineDirection.Expense);
        await home.AddLineAsync(home.Food, "Unplanned", LineDirection.Expense);
        Guid fun = (await home.PostAsync<CategoryDto>($"/api/budgets/{home.Year}/categories", new AddCategoryRequest("Fun"))).Id;
        Guid movies = await home.AddLineAsync(fun, "Movies", LineDirection.Expense);
        PayslipDto payslip = await home.PostAsync<PayslipDto>($"/api/budgets/{home.Year}/payslips", new CreatePayslipRequest(home.Member, "Main job"));
        Guid earning = (await home.PostAsync<LineDto>($"/api/budgets/{home.Year}/lines", new AddLineRequest(
            payslip.NetPay.CategoryId, "Gross", LineDirection.Income, LineType.Fixed, null, null, PayslipId: payslip.Id, PayslipKind: PayslipKind.Earning))).Id;
        string netPay = $"{(await home.PlanAsync()).Categories.Single(category => category.Id == payslip.NetPay.CategoryId).Name} · {payslip.NetPay.Name}";
        await home.PlanAsync(home.Groceries, 3, 3_000m);
        await home.PlanAsync(home.Groceries, 4, 3_100m);
        await home.PlanAsync(home.Transport, 3, 800m);
        await home.PlanAsync(home.Salary, 3, 20_000m);
        await home.PlanAsync(nothing, 3, 400m);
        await home.PlanAsync(movies, 3, 250m);
        await home.PlanAsync(earning, 3, 9_000m);
        await home.TypeInAsync(home.Transport, new DateOnly(home.Year, 3, 9), 12m);
        await home.PostAsync<PaymentDto>($"/api/budgets/{home.Year}/payments", new RecordPaymentRequest(
            PaymentKind.ExpensePayment, new DateOnly(home.Year, 3, 5), 90m, home.Member, null, [new PaymentSplitRequest(null, fun, 90m)], SaveAnyway: true));
        (await home.Client.PostAsync($"/api/budgets/{home.Year}/lines/{nothing}/months/3/nothing-this-month", null, Cancellation)).IsSuccessStatusCode.ShouldBeTrue();
        await home.UploadFinishedAsync(WholeMonth(home));
        string view = $"/api/budgets/{home.Year}/views/members/{home.Member}";
        string plan = await home.Client.GetStringAsync($"/api/budgets/{home.Year}/plan", Cancellation);
        string before = await home.Client.GetStringAsync(view, Cancellation);

        IHtmlDocument page = await home.PageAsync($"/statements/not-found?year={home.Year}");

        MonthsOf(page).ShouldBe([$"March {home.Year}"]);
        // The payslip is reported by its net pay, the only line of it that takes payments
        LinesOf(page).ShouldBe(["Food · Groceries R 3 000.00", "Pay · Salary R 20 000.00", $"{netPay} R 9 000.00"], ignoreOrder: true);
        (await home.Client.GetStringAsync(view, Cancellation)).ShouldBe(before);
        (await home.Client.GetStringAsync($"/api/budgets/{home.Year}/plan", Cancellation)).ShouldBe(plan);
    }

    [Test]
    public async Task ALineOpensItsMonthAndLeavesOnceSomethingIsRecorded()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await home.PlanAsync(home.Groceries, 3, 3_000m);
        string statement = await home.UploadAsync(WholeMonth(home));
        IHtmlDocument undecided = await home.PageAsync(statement);
        string rail = (await home.PageAsync($"/budgets?year={home.Year}&panel=payments")).ByTestId("planned-not-found").GetAttribute("href")!;
        IHtmlDocument unfinished = await home.PageAsync(rail);
        await home.ChooseAsync(statement, 1, null, ("what", "not-a-payment"));
        await home.ConfirmAsync(statement);

        string link = (await home.PageAsync(statement)).ByTestId("statement-not-found").GetAttribute("href")!;
        IHtmlDocument listed = await home.PageAsync(link);
        IHtmlDocument grid = await home.PageAsync(listed.ByTestId("not-found-line").GetAttribute("href")!);
        await home.TypeInAsync(home.Groceries, new DateOnly(home.Year, 3, 9), 12m);
        IHtmlDocument recorded = await home.PageAsync(link);

        undecided.FindByTestId("statement-not-found").ShouldBeNull();
        unfinished.ByTestId("not-found-empty").TextContent.ShouldContain($"No month of {home.Year} is covered by finished statements yet.");
        unfinished.ByTestId("not-found-close").GetAttribute("href").ShouldBe($"/budgets?year={home.Year}&panel=payments");
        listed.ByTestId("not-found-close").GetAttribute("href").ShouldBe(statement);
        LinesOf(listed).ShouldBe(["Food · Groceries R 3 000.00"]);
        grid.ByTestId("budget-payments").TextContent.ShouldContain("Groceries");
        grid.FindByTestId("budget-payments-nothing").ShouldNotBeNull();
        LinesOf(recorded).ShouldBeEmpty();
        MonthsOf(recorded).ShouldBe([$"March {home.Year}"]);
        recorded.ByTestId("not-found-nothing").TextContent.ShouldBe("Every planned line has a payment.");
    }

    [Test]
    public async Task TheNoteNamesWhatTheLatestMonthWaitsFor()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await using PostgresTestWebApplicationFactory april = StatementHosts.Create(
            fixture, keepStatements: true, now: new DateTimeOffset(home.Year, 4, 10, 8, 0, 0, TimeSpan.Zero));
        using HttpClient client = await april.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        string member = (await home.PageAsync("/statements")).ByTestId("statement-member").QuerySelector("option[selected]")!.TextContent.Trim();

        IHtmlDocument none = await OpenAsync();
        await home.UploadFinishedAsync(home.Card("February", lastDay: 28).Row("02 Feb", "Own Savings", "500.00"));
        await home.UploadFinishedAsync(WholeMonth(home));
        IHtmlDocument missing = await OpenAsync();
        string card = await home.UploadAsync(home.Card(lastDay: 31).Row("02 Mar", "Own Savings", "500.00"));
        IHtmlDocument unfinished = await OpenAsync();
        await home.ChooseAsync(card, 1, null, ("what", "not-a-payment"));
        await home.ConfirmAsync(card);
        IHtmlDocument covered = await OpenAsync();

        none.ByTestId("not-found-empty").TextContent.ShouldContain("No statements are imported yet.");
        WaitingOf(none).ShouldBeEmpty();
        WaitingOf(missing).ShouldBe([$"Waiting for a credit card statement from {member} that covers all of March."]);
        MonthsOf(missing).ShouldBeEmpty();
        WaitingOf(unfinished).ShouldBe([$"Waiting for {member}'s credit card statement for March to be finished."]);
        WaitingOf(covered).ShouldBeEmpty();
        MonthsOf(covered).ShouldBe([$"March {home.Year}"]);

        async Task<IHtmlDocument> OpenAsync() =>
            await (await client.GetAsync($"/statements/not-found?year={home.Year}", Cancellation)).DocumentAsync();
    }

    [Test]
    public async Task AYearWithNoBudgetSaysSo()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, withBudget: false);

        IHtmlDocument page = await home.PageAsync($"/statements/not-found?year={home.Year}");

        page.ByTestId("not-found-empty").TextContent.ShouldContain($"There is no {home.Year} budget yet.");
        page.ByTestId("not-found-budget").GetAttribute("href").ShouldBe($"/budgets?year={home.Year}");
    }
}
