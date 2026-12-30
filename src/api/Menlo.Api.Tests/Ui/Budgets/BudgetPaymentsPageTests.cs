using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The payments row under a line in the budget grid, against a real PostgreSQL database with the current month pinned
/// to May: each line's actual leads to its month, the row lists the month's payments and offers Nothing this month while
/// none is recorded, and the form fills in what it can, refreshes as the kind, note and splits change, and records
/// the payment through the same handler as the JSON endpoint.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetPaymentsPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task EveryActualOnALineLeadsToItsMonthsPayments()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] cells = [.. LineRow(page, "Water").QuerySelectorAll("[data-testid='budget-line-amount']")];

        IElement march = cells[2].ByTestId("budget-actual");
        march.TagName.ShouldBe("A");
        march.GetAttribute("href").ShouldContain($"pay={setup.Water}-3");
        march.GetAttribute("hx-get").ShouldBe(march.GetAttribute("href"));
        march.GetAttribute("aria-expanded").ShouldBe("false");
        page.FindByTestId("budget-payments").ShouldBeNull();
    }

    [Test]
    public async Task OpeningAMonthShowsItsPaymentsUnderTheLineWithTheMonthOutlined()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);

        IHtmlDocument page = await setup.PageAsync(3);
        IElement row = page.ByTestId("budget-payments-row");
        IElement[] payments = [.. page.QuerySelectorAll("[data-testid='budget-payment']")];

        row.PreviousElementSibling!.GetAttribute("data-testid").ShouldBe("budget-line-row");
        page.ByTestId("budget-payments-title").TextContent.ShouldBe("Payments in March");
        payments.Length.ShouldBe(1);
        payments[0].ByTestId("budget-payment-note").TextContent.ShouldBe("Municipality");
        payments[0].ByTestId("budget-payment-member").TextContent.ShouldBe("Budget Test Member");
        Plain(payments[0].ByTestId("budget-payment-share").TextContent).ShouldContain("250.00");
        LineCells(page, "Water")[2].ByTestId("budget-actual").GetAttribute("aria-expanded").ShouldBe("true");
        LineCells(page, "Water")[2].ByTestId("budget-actual").GetAttribute("href").ShouldNotContain("pay=");
        page.FindByTestId("budget-payments-nothing").ShouldBeNull();
    }

    [Test]
    public async Task AMonthWithNothingRecordedOffersNothingThisMonthAndTheFormOpen()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync(3);

        page.ByTestId("budget-payments-empty").TextContent.ShouldBe("Nothing recorded yet.");
        page.ByTestId("budget-payments-nothing").GetAttribute("hx-post").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Water}/months/3/nothing-this-month");
        page.ByTestId("budget-payments-add").HasAttribute("open").ShouldBeTrue();
    }

    [Test]
    public async Task TheFormFillsInTheKindTheLineTheMemberAndTheFirstOfAMonthThatIsNotThisOne()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync(3);

        ((IHtmlSelectElement)page.ByTestId("budget-payment-kind")).Value.ShouldBe("ExpensePayment");
        ((IHtmlInputElement)page.ByTestId("budget-payment-date")).Value.ShouldBe($"{setup.Year}-03-01");
        ((IHtmlSelectElement)page.ByTestId("budget-payment-member")).Value.ShouldBe(setup.Member.Id.Value.ToString());
        ((IHtmlSelectElement)page.ByTestId("budget-payment-split-target")).Value.ShouldBe($"line:{setup.Water}");
    }

    [Test]
    public async Task TheFormFillsInTodayForTheCurrentMonth()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await setup.PageAsync(5);

        ((IHtmlInputElement)page.ByTestId("budget-payment-date")).Value.ShouldBe($"{setup.Year}-05-10");
    }

    [Test]
    public async Task OnlyLinesAndCategoriesThatSuitTheKindAreOffered()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument expense = await setup.PageAsync(3);
        IHtmlDocument income = await (await setup.RefreshAsync(Form(setup, "IncomePayment", "kind"))).DocumentAsync();

        string[] expenseOptions = [.. ((IHtmlSelectElement)expense.ByTestId("budget-payment-split-target")).Options.Select(o => o.Value)];
        string[] incomeOptions = [.. ((IHtmlSelectElement)income.ByTestId("budget-payment-split-target")).Options.Select(o => o.Value)];

        expenseOptions.ShouldContain($"line:{setup.Water}");
        expenseOptions.ShouldContain($"line:{setup.Rates}");
        expenseOptions.ShouldContain($"category:{setup.Home}");
        expenseOptions.ShouldNotContain($"line:{setup.Salary}");
        incomeOptions.ShouldContain($"line:{setup.Salary}");
        incomeOptions.ShouldNotContain($"line:{setup.Water}");
        // The expense line that was picked doesn't suit an income payment, so the split is cleared
        ((IHtmlSelectElement)income.ByTestId("budget-payment-split-target")).Value.ShouldBe(string.Empty);
    }

    [Test]
    public async Task ANoteThatMatchesAnEarlierPaymentPicksItsLineAndSaysSo()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(2, "Municipality", 250m, setup.Rates);

        IHtmlDocument form = await (await setup.RefreshAsync(Form(setup, "ExpensePayment", "note", note: " municipality "))).DocumentAsync();

        ((IHtmlSelectElement)form.ByTestId("budget-payment-split-target")).Value.ShouldBe($"line:{setup.Rates}");
        form.ByTestId("budget-payment-form").TextContent.ShouldContain("Picked from your last payment at \"Municipality\".");
    }

    [Test]
    public async Task AddingASplitAddsARowWithItsOwnAmountAndRemovingOneTakesItAway()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument added = await (await setup.RefreshAsync(Form(setup, "ExpensePayment", "add-split", amount: "100"))).DocumentAsync();
        IHtmlDocument removed = await (await setup.RefreshAsync(
            Form(setup, "ExpensePayment", "remove-split-1", amount: "100", splits: [($"line:{setup.Water}", "60"), ($"line:{setup.Rates}", "40")]))).DocumentAsync();

        added.QuerySelectorAll("[data-testid='budget-payment-split']").Length.ShouldBe(2);
        added.QuerySelectorAll("[data-testid='budget-payment-split-amount']").Length.ShouldBe(2);
        removed.QuerySelectorAll("[data-testid='budget-payment-split']").Length.ShouldBe(1);
        removed.FindByTestId("budget-payment-split-amount").ShouldBeNull();
    }

    [Test]
    public async Task AMemberChosenByHandIsKeptWhenTheLinesChange()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument form = await (await setup.RefreshAsync(
            Form(setup, "ExpensePayment", "split", member: setup.Other.Id.Value.ToString(), memberPicked: true))).DocumentAsync();

        ((IHtmlSelectElement)form.ByTestId("budget-payment-member")).Value.ShouldBe(setup.Other.Id.Value.ToString());
    }

    [Test]
    public async Task SavingAPaymentRecordsItAndReloadsTheFrame()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.SaveAsync(Form(setup, "ExpensePayment", null, amount: "250.50", note: "Municipality"));
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        MonthPaymentDto[] listed = await setup.ListAsync(3);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Payment recorded.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        listed.Single().SplitAmount.ShouldBe(250.50m);
        listed.Single().Note.ShouldBe("Municipality");
    }

    [Test]
    public async Task ASplitPaymentRecordsEachSplitAndAnUnsortedOneOnACategory()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.SaveAsync(Form(
            setup,
            "ExpensePayment",
            null,
            amount: "100",
            splits: [($"line:{setup.Water}", "60"), ($"category:{setup.Home}", "40")]));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        MonthPaymentDto[] listed = await setup.ListAsync(3);
        listed.Single().SplitAmount.ShouldBe(60m);
        listed.Single().PaymentAmount.ShouldBe(100m);
    }

    [Test]
    [Arguments("amount", "", "Enter the amount")]
    [Arguments("amount", "0", "")]
    [Arguments("date", "", "Choose the date")]
    public async Task APaymentThatCantBeRecordedComesBackWithItsErrorsAndNothingSaved(string field, string value, string message)
    {
        await using Setup setup = await SetupAsync();
        List<KeyValuePair<string, string>> form = Form(setup, "ExpensePayment", null, amount: "50");
        form.RemoveAll(pair => pair.Key == field);
        form.Add(new(field, value));

        HttpResponseMessage response = await setup.SaveAsync(form);
        IHtmlDocument body = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        body.ByTestId("budget-payment-form").TextContent.ShouldContain(message);
        (await setup.ListAsync(3)).ShouldBeEmpty();
    }

    [Test]
    public async Task NothingThisMonthRecordsItAndThenIsNoLongerOffered()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines/{setup.Water}/months/3/nothing-this-month");
        IHtmlDocument page = await setup.PageAsync(3);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Triggers().ShouldContain("budget-changed");
        page.FindByTestId("budget-payments-nothing").ShouldBeNull();
        page.ByTestId("budget-payment").GetAttribute("data-nothing").ShouldBe("true");
    }

    [Test]
    public async Task NothingThisMonthWhenSomethingIsRecordedSaysSoInAToast()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{setup.Year}/lines/{setup.Water}/months/3/nothing-this-month");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Triggers().ShouldContain("\"tone\":\"error\"");
    }

    [Test]
    public async Task ALineThatHasGoneClosesTheRowWithAToast()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"/budgets/{setup.Year}/lines/{Guid.NewGuid()}/months/3/payments/refresh", [new("kind", "ExpensePayment")]);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Triggers().ShouldContain("budget-changed");
    }

    [Test]
    public async Task APayAddressThatNamesNothingShowsNoRow()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all&pay=nonsense-3", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-payments").ShouldBeNull();
    }

    [Test]
    public async Task ThePayTargetReadsALineAndAMonthAndNothingElse()
    {
        Guid line = Guid.NewGuid();

        BudgetPaymentsTarget.Parse($"{line}-7").ShouldBe(new BudgetPaymentsTarget(line, 7));
        BudgetPaymentsTarget.Parse($"{line}-13").ShouldBeNull();
        BudgetPaymentsTarget.Parse($"{line}-0").ShouldBeNull();
        BudgetPaymentsTarget.Parse("x-3").ShouldBeNull();
        BudgetPaymentsTarget.Parse(null).ShouldBeNull();
        await Task.CompletedTask;
    }

    [Test]
    public async Task EachPaymentOffersChangeAndRemoveWithAConfirmAndNothingThisMonthOnlyRemove()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        Guid id = (await setup.ListAsync(3)).Single().PaymentId;

        IElement row = (await setup.PageAsync(3)).ByTestId("budget-payment");

        row.ByTestId("budget-payment-change").GetAttribute("hx-get").ShouldBe($"/budgets/{setup.Year}/lines/{setup.Water}/months/3/payments/{id}/change");
        row.ByTestId("budget-payment-change").GetAttribute("hx-target").ShouldBe("closest li");
        row.ByTestId("budget-payment-remove").GetAttribute("hx-delete").ShouldBe($"/budgets/{setup.Year}/payments/{id}");
        Plain(row.ByTestId("budget-payment-remove").GetAttribute("hx-confirm")!).ShouldContain("R 250.00");

        await using Setup quiet = await SetupAsync();
        (await quiet.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{quiet.Year}/lines/{quiet.Water}/months/3/nothing-this-month", [])).EnsureSuccessStatusCode();
        IElement nothing = (await quiet.PageAsync(3)).ByTestId("budget-payment");
        nothing.FindByTestId("budget-payment-change").ShouldBeNull();
        nothing.ByTestId("budget-payment-remove").GetAttribute("hx-delete").ShouldNotBeNull();
    }

    [Test]
    public async Task ChangeOpensThePaymentsFormInItsRowFilledInAndCancelPutsTheRowBack()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        Guid id = (await setup.ListAsync(3)).Single().PaymentId;
        string url = $"/budgets/{setup.Year}/lines/{setup.Water}/months/3/payments/{id}";

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"{url}/change", [])).DocumentAsync();
        IElement row = form.ByTestId("budget-payment");

        row.GetAttribute("data-editing").ShouldBe("true");
        ((IHtmlInputElement)row.ByTestId("budget-payment-amount")).Value.ShouldBe("250.00");
        ((IHtmlInputElement)row.ByTestId("budget-payment-note")).Value.ShouldBe("Municipality");
        ((IHtmlInputElement)row.ByTestId("budget-payment-date")).Value.ShouldBe($"{setup.Year}-03-14");
        ((IHtmlSelectElement)row.ByTestId("budget-payment-split-target")).Value.ShouldBe($"line:{setup.Water}");
        row.ByTestId("budget-payment-form").GetAttribute("hx-post").ShouldBe(url);
        row.ByTestId("budget-payment-save").TextContent.Trim().ShouldBe("Save payment");
        row.ByTestId("budget-payment-cancel").GetAttribute("hx-get").ShouldBe(url);
        row.QuerySelector("input[name='payment-id']")!.GetAttribute("value").ShouldBe(id.ToString());

        IHtmlDocument back = await (await setup.Client.HtmxAsync(HttpMethod.Get, url, [])).DocumentAsync();
        back.ByTestId("budget-payment-note").TextContent.ShouldBe("Municipality");
        back.FindByTestId("budget-payment-form").ShouldBeNull();
    }

    [Test]
    public async Task SavingAChangeUpdatesThePaymentAndReloadsTheFrame()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        Guid id = (await setup.ListAsync(3)).Single().PaymentId;

        HttpResponseMessage response = await setup.ChangeAsync(id, amount: "300.00", note: "Council");
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());
        MonthPaymentDto listed = (await setup.ListAsync(3)).Single();

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Payment changed.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        listed.PaymentId.ShouldBe(id);
        listed.SplitAmount.ShouldBe(300m);
        listed.Note.ShouldBe("Council");
    }

    [Test]
    public async Task AChangeThatBreaksARuleComesBackWithItsErrorsAndNothingChanged()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        Guid id = (await setup.ListAsync(3)).Single().PaymentId;

        HttpResponseMessage response = await setup.ChangeAsync(id, amount: "abc");
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        form.ByTestId("budget-payment-form").TextContent.ShouldContain("Enter the amount");
        (await setup.ListAsync(3)).Single().SplitAmount.ShouldBe(250m);
    }

    [Test]
    public async Task RemovingAPaymentDeletesItAndReloadsTheFrame()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        Guid id = (await setup.ListAsync(3)).Single().PaymentId;

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/payments/{id}", []);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Payment removed.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        (await setup.ListAsync(3)).ShouldBeEmpty();
    }

    [Test]
    public async Task ARemovedPaymentThatIsAlreadyGoneSaysSoInAToast()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{setup.Year}/payments/{Guid.NewGuid()}", []);
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
    }

    [Test]
    public async Task ChangingAPaymentIntoAPossibleDuplicateWarnsAndSavesNothingUntilSaveAnyway()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        await setup.RecordAsync(3, "Electricity", 300m);
        Guid electricity = (await setup.ListAsync(3)).Single(payment => payment.Note == "Electricity").PaymentId;

        HttpResponseMessage warned = await setup.ChangeAsync(electricity, amount: "250.00");
        IHtmlDocument form = await warned.DocumentAsync();

        warned.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Plain(form.ByTestId("budget-payment-duplicate").TextContent).ShouldContain("A R 250.00 payment on this date is already recorded by Test User, on Water.");
        form.ByTestId("budget-payment-save-anyway").GetAttribute("hx-vals").ShouldContain("save-anyway");
        form.ByTestId("budget-payment-duplicate-cancel").ShouldNotBeNull();
        (await setup.ListAsync(3)).Single(payment => payment.PaymentId == electricity).SplitAmount.ShouldBe(300m);

        HttpResponseMessage saved = await setup.ChangeAsync(electricity, amount: "250.00", saveAnyway: true);

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.ListAsync(3)).Single(payment => payment.PaymentId == electricity).SplitAmount.ShouldBe(250m);
    }

    [Test]
    public async Task AddingAPossibleDuplicateWarnsAndSaveAnywayRecordsIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        List<KeyValuePair<string, string>> form = Form(setup, "ExpensePayment", null, amount: "250.00", note: "Again");
        form.RemoveAll(pair => pair.Key == "date");
        form.Add(new("date", $"{setup.Year}-03-14"));

        HttpResponseMessage warned = await setup.SaveAsync(form);
        (await setup.ListAsync(3)).Length.ShouldBe(1);
        form.Add(new("save-anyway", "true"));
        HttpResponseMessage saved = await setup.SaveAsync(form);

        warned.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await warned.DocumentAsync()).ByTestId("budget-payment-duplicate").TextContent.ShouldContain("already recorded");
        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.ListAsync(3)).Length.ShouldBe(2);
    }

    [Test]
    public async Task MovingTheDateIntoAnotherYearEmptiesTheSplitsWithAHintAndAnotherDayInThatYearKeepsThem()
    {
        await using Setup setup = await SetupAsync(TestYears.NextWithTheYearAfter());
        await setup.RecordAsync(3, "Municipality", 250m);
        Guid id = (await setup.ListAsync(3)).Single().PaymentId;
        string url = $"/budgets/{setup.Year}/lines/{setup.Water}/months/3/payments/refresh";

        List<KeyValuePair<string, string>> moved = setup.ChangeForm(id, date: $"{setup.Year + 1}-03-14", changed: "date");
        IHtmlDocument next = await (await setup.Client.HtmxAsync(HttpMethod.Post, url, moved)).DocumentAsync();

        next.ByTestId("budget-payment-year-hint").TextContent.ShouldContain($"moves to {setup.Year + 1}");
        ((IHtmlSelectElement)next.ByTestId("budget-payment-split-target")).Value.ShouldBe(string.Empty);

        // Another day in that year leaves what was picked again alone
        List<KeyValuePair<string, string>> again = setup.ChangeForm(id, date: $"{setup.Year + 1}-03-20", changed: "date", dateYear: $"{setup.Year + 1}", target: string.Empty);
        IHtmlDocument stay = await (await setup.Client.HtmxAsync(HttpMethod.Post, url, again)).DocumentAsync();
        stay.ByTestId("budget-payment-year-hint").ShouldNotBeNull();

        // Back in the budget's year there is no hint
        List<KeyValuePair<string, string>> home = setup.ChangeForm(id, date: $"{setup.Year}-03-20", changed: "date", dateYear: $"{setup.Year + 1}");
        (await (await setup.Client.HtmxAsync(HttpMethod.Post, url, home)).DocumentAsync()).FindByTestId("budget-payment-year-hint").ShouldBeNull();
    }

    [Test]
    public async Task ChangingTheDateIntoAYearWithNoBudgetIsRefusedAndTheFormStays()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        Guid id = (await setup.ListAsync(3)).Single().PaymentId;

        HttpResponseMessage response = await setup.ChangeAsync(id, date: $"{TestYears.Next()}-03-14");

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await setup.ListAsync(3)).Single().PaymentId.ShouldBe(id);
    }

    private static string Plain(string text) => string.Join(' ', text.Replace(' ', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IElement CategoryRow(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-category-row']")
            .Single(row => row.ByTestId("budget-category-name").TextContent.Trim() == name);

    private static IElement LineRow(IHtmlDocument page, string name) =>
        page.QuerySelectorAll("[data-testid='budget-line-row']")
            .Single(row => row.ByTestId("budget-line-name").TextContent.Trim() == name);

    private static IElement[] LineCells(IHtmlDocument page, string name) =>
        [.. LineRow(page, name).QuerySelectorAll("[data-testid='budget-line-amount']")];

    [Test]
    public async Task ACategorysActualLeadsToItsMonthAndOpensItsLinesSplitsAndItsUnsortedSplits()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordAsync(3, "Municipality", 250m);
        await setup.RecordAsync(3, "Council", 100m, line: setup.Rates);
        await setup.RecordUnsortedAsync(3, "Plumber", 400m);

        IHtmlDocument closed = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();
        IElement[] cells = [.. CategoryRow(closed, "Home").QuerySelectorAll("[data-testid='budget-category-amount']")];
        IElement march = cells[2].ByTestId("budget-actual");
        march.TagName.ShouldBe("A");
        march.GetAttribute("href").ShouldContain($"pay=c.{setup.Home}-3");
        march.GetAttribute("aria-expanded").ShouldBe("false");
        closed.FindByTestId("budget-payments").ShouldBeNull();

        IHtmlDocument page = await setup.CategoryPageAsync(3);
        IElement[] payments = [.. page.QuerySelectorAll("[data-testid='budget-payment']")];

        page.ByTestId("budget-payments-row").PreviousElementSibling!.GetAttribute("data-testid").ShouldBe("budget-category-row");
        page.ByTestId("budget-payments-title").TextContent.ShouldBe("Payments in March");
        page.ByTestId("budget-payments-line").TextContent.ShouldBe("Home");
        payments.Length.ShouldBe(3);
        payments.Select(row => row.ByTestId("budget-payment-note").TextContent).ShouldBe(["Municipality", "Council", "Plumber"], ignoreOrder: true);
        payments.Single(row => row.ByTestId("budget-payment-note").TextContent == "Council").ByTestId("budget-payment-line").TextContent.ShouldBe("Rates");
        IElement plumber = payments.Single(row => row.ByTestId("budget-payment-note").TextContent == "Plumber");
        plumber.FindByTestId("budget-payment-line").ShouldBeNull();
        plumber.FindByTestId("budget-payment-unsorted").ShouldNotBeNull();
        plumber.ByTestId("budget-payment-sort").GetAttribute("hx-get").ShouldContain("/sort");
        payments.Count(row => row.FindByTestId("budget-payment-sort") is not null).ShouldBe(1);
        payments.ShouldAllBe(row => row.FindByTestId("budget-payment-change") == null && row.FindByTestId("budget-payment-remove") == null);
        page.FindByTestId("budget-payments-add").ShouldBeNull();
        page.FindByTestId("budget-payments-nothing").ShouldBeNull();
        CategoryRow(page, "Home").QuerySelectorAll("[data-testid='budget-category-amount']")[2].ByTestId("budget-actual").GetAttribute("aria-expanded").ShouldBe("true");
    }

    [Test]
    public async Task ACategoryThatHasGoneOrIsntInTheYearOpensNothing()
    {
        await using Setup setup = await SetupAsync();

        IHtmlDocument page = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all&pay=c.{Guid.NewGuid()}-3", Cancellation)).DocumentAsync();

        page.FindByTestId("budget-payments").ShouldBeNull();
    }

    [Test]
    public async Task SortItOpensTheLinesOfTheCategoryThatSuitTheKindAndCancelPutsTheRowBack()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordUnsortedAsync(3, "Plumber", 400m);
        MonthPaymentDto split = (await setup.ListCategoryAsync(3)).Single();
        string url = $"/budgets/{setup.Year}/categories/{setup.Home}/months/3/payments/{split.PaymentId}/splits/{split.SplitId}";

        IHtmlDocument form = await (await setup.Client.HtmxAsync(HttpMethod.Get, $"{url}/sort", [])).DocumentAsync();
        IElement row = form.ByTestId("budget-payment");

        row.GetAttribute("data-sorting").ShouldBe("true");
        Plain(row.ByTestId("budget-payment-sort-summary").TextContent).ShouldContain("R 400.00 unsorted on Home");
        row.ByTestId("budget-payment-sort-form").GetAttribute("hx-post").ShouldBe($"{url}/sort");
        row.ByTestId("budget-payment-sort-cancel").GetAttribute("hx-get").ShouldBe(url);
        IHtmlSelectElement select = (IHtmlSelectElement)row.ByTestId("budget-payment-sort-line");
        select.Options.Where(option => option.Value.Length > 0).Select(option => option.Text).ShouldBe(["Water", "Rates"], ignoreOrder: true);

        IHtmlDocument back = await (await setup.Client.HtmxAsync(HttpMethod.Get, url, [])).DocumentAsync();
        back.ByTestId("budget-payment-note").TextContent.ShouldBe("Plumber");
        back.ByTestId("budget-payment-sort").ShouldNotBeNull();
        back.FindByTestId("budget-payment-sort-form").ShouldBeNull();
    }

    [Test]
    public async Task SortingASplitPutsItOnTheLineAndReloadsTheFrame()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordUnsortedAsync(3, "Plumber", 400m);
        MonthPaymentDto split = (await setup.ListCategoryAsync(3)).Single();

        HttpResponseMessage response = await setup.SortAsync(split, setup.Rates.ToString());
        using JsonDocument triggers = JsonDocument.Parse(response.Triggers());

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("message").GetString().ShouldBe("Payment sorted.");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        MonthPaymentDto sorted = (await setup.ListCategoryAsync(3)).Single();
        sorted.LineId.ShouldBe(setup.Rates);
        sorted.IsUnsorted.ShouldBeFalse();
        (await setup.CategoryPageAsync(3)).FindByTestId("budget-payment-sort").ShouldBeNull();
    }

    [Test]
    public async Task SortingWithoutALineOrOnALineThatDoesntSuitComesBackWithTheReason()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordUnsortedAsync(3, "Plumber", 400m);
        MonthPaymentDto split = (await setup.ListCategoryAsync(3)).Single();

        HttpResponseMessage none = await setup.SortAsync(split, string.Empty);
        HttpResponseMessage elsewhere = await setup.SortAsync(split, setup.Salary.ToString());

        none.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await none.DocumentAsync()).ByTestId("budget-payment").TextContent.ShouldContain("Choose the line to put it on.");
        elsewhere.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await elsewhere.DocumentAsync()).ByTestId("budget-payment-sort-error").ShouldNotBeNull();
        (await setup.ListCategoryAsync(3)).Single().IsUnsorted.ShouldBeTrue();
    }

    [Test]
    public async Task ASplitThatIsAlreadySortedOrGoneSaysSoInAToast()
    {
        await using Setup setup = await SetupAsync();
        await setup.RecordUnsortedAsync(3, "Plumber", 400m);
        MonthPaymentDto split = (await setup.ListCategoryAsync(3)).Single();
        (await setup.SortAsync(split, setup.Water.ToString())).EnsureSuccessStatusCode();

        HttpResponseMessage again = await setup.SortAsync(split, setup.Rates.ToString());
        HttpResponseMessage form = await setup.Client.HtmxAsync(
            HttpMethod.Get,
            $"/budgets/{setup.Year}/categories/{setup.Home}/months/3/payments/{split.PaymentId}/splits/{split.SplitId}/sort",
            []);
        using JsonDocument triggers = JsonDocument.Parse(again.Triggers());

        again.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        triggers.RootElement.GetProperty("mnl:toast").GetProperty("tone").GetString().ShouldBe("error");
        triggers.RootElement.TryGetProperty("budget-changed", out _).ShouldBeTrue();
        form.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await setup.ListCategoryAsync(3)).Single().LineId.ShouldBe(setup.Water);
    }

    private static List<KeyValuePair<string, string>> Form(
        Setup setup,
        string kind,
        string? changed,
        string amount = "",
        string note = "",
        string? member = null,
        bool memberPicked = false,
        (string Target, string Amount)[]? splits = null)
    {
        List<KeyValuePair<string, string>> form =
        [
            new("kind", kind),
            new("date", $"{setup.Year}-03-01"),
            new("amount", amount),
            new("member", member ?? setup.Member.Id.Value.ToString()),
            new("member-picked", memberPicked ? "true" : "false"),
            new("note", note)
        ];
        foreach ((string target, string splitAmount) in splits ?? [($"line:{setup.Water}", string.Empty)])
        {
            form.Add(new("split-target", target));
            form.Add(new("split-amount", splitAmount));
        }

        if (changed is not null)
        {
            form.Add(new("changed", changed));
        }

        return form;
    }

    private Task<Setup> SetupAsync() => SetupAsync(TestYears.Next());

    private async Task<Setup> SetupAsync(int year)
    {
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 5, 10, 10, 0, 0, TimeSpan.Zero), useRealStampFactories: true);
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        Guid home = await AddCategoryAsync(client, year, "Home");
        Guid work = await AddCategoryAsync(client, year, "Work");
        User member = await ProvisionAsync(factory, "Budget Test Member");
        User other = await ProvisionAsync(factory, "Other Member");

        Guid water = await AddLineAsync(client, year, home, member, "Water", LineDirection.Expense);
        Guid rates = await AddLineAsync(client, year, home, member, "Rates", LineDirection.Expense);
        Guid salary = await AddLineAsync(client, year, work, member, "Salary", LineDirection.Income);

        return new Setup(factory, client, year, member, other, home, water, rates, salary);
    }

    private static async Task<User> ProvisionAsync(PostgresTestWebApplicationFactory factory, string name) =>
        await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: name);

    private static async Task<Guid> AddCategoryAsync(HttpClient client, int year, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest(name), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull().Id;
    }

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
                direction == LineDirection.Income ? new BeneficiaryDto(MemberId: payer.Id.Value) : new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull().Id;
    }

    private sealed class Setup(
        PostgresTestWebApplicationFactory factory,
        HttpClient client,
        int year,
        User member,
        User other,
        Guid home,
        Guid water,
        Guid rates,
        Guid salary) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public int Year => year;

        public User Member => member;

        public User Other => other;

        public Guid Home => home;

        public Guid Water => water;

        public Guid Rates => rates;

        public Guid Salary => salary;

        public async Task<IHtmlDocument> PageAsync(int month) =>
            await (await client.GetAsync($"/budgets?year={year}&open=all&pay={water}-{month}", Cancellation)).DocumentAsync();

        public async Task<IHtmlDocument> CategoryPageAsync(int month) =>
            await (await client.GetAsync($"/budgets?year={year}&open=all&pay=c.{home}-{month}", Cancellation)).DocumentAsync();

        public async Task<MonthPaymentDto[]> ListCategoryAsync(int month) =>
            (await client.GetFromJsonAsync<MonthPaymentDto[]>($"/api/budgets/{year}/categories/{home}/months/{month}/payments", Json, Cancellation)).ShouldNotBeNull();

        public async Task RecordUnsortedAsync(int month, string note, decimal amount)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/payments",
                new RecordPaymentRequest(
                    PaymentKind.ExpensePayment,
                    new DateOnly(year, month, 20),
                    amount,
                    member.Id.Value,
                    note,
                    [new PaymentSplitRequest(null, home, amount)]),
                Cancellation);
            response.EnsureSuccessStatusCode();
        }

        public Task<HttpResponseMessage> SortAsync(MonthPaymentDto split, string line) =>
            client.HtmxAsync(
                HttpMethod.Post,
                $"/budgets/{year}/categories/{home}/months/{split.Date.Month}/payments/{split.PaymentId}/splits/{split.SplitId}/sort",
                [new("line", line)]);

        public Task<HttpResponseMessage> RefreshAsync(List<KeyValuePair<string, string>> form) =>
            client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/lines/{water}/months/3/payments/refresh", form);

        public Task<HttpResponseMessage> SaveAsync(List<KeyValuePair<string, string>> form) =>
            client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/lines/{water}/months/3/payments", form);

        public async Task<MonthPaymentDto[]> ListAsync(int month) =>
            (await client.GetFromJsonAsync<MonthPaymentDto[]>($"/api/budgets/{year}/lines/{water}/months/{month}/payments", Json, Cancellation)).ShouldNotBeNull();

        public async Task RecordAsync(int month, string note, decimal amount, Guid? line = null)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(
                $"/api/budgets/{year}/payments",
                new RecordPaymentRequest(
                    PaymentKind.ExpensePayment,
                    new DateOnly(year, month, 14),
                    amount,
                    member.Id.Value,
                    note,
                    [new PaymentSplitRequest(line ?? water, null, amount)]),
                Cancellation);
            response.EnsureSuccessStatusCode();
        }

        public async Task<HttpResponseMessage> ChangeAsync(
            Guid paymentId,
            string amount = "250.00",
            string note = "Municipality",
            string? date = null,
            bool saveAnyway = false)
        {
            List<KeyValuePair<string, string>> form = ChangeForm(paymentId, date ?? $"{year}-03-14", amount: amount, note: note);
            if (saveAnyway)
            {
                form.Add(new("save-anyway", "true"));
            }

            return await client.HtmxAsync(HttpMethod.Post, $"/budgets/{year}/lines/{water}/months/3/payments/{paymentId}", form);
        }

        public List<KeyValuePair<string, string>> ChangeForm(
            Guid paymentId,
            string date,
            string? changed = null,
            string amount = "250.00",
            string note = "Municipality",
            string? dateYear = null,
            string? target = null)
        {
            List<KeyValuePair<string, string>> form =
            [
                new("payment-id", paymentId.ToString()),
                new("date-year", dateYear ?? year.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new("kind", "ExpensePayment"),
                new("date", date),
                new("amount", amount),
                new("member", member.Id.Value.ToString()),
                new("member-picked", "true"),
                new("note", note),
                new("split-target", target ?? $"line:{water}"),
                new("split-amount", string.Empty)
            ];
            if (changed is not null)
            {
                form.Add(new("changed", changed));
            }

            return form;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
