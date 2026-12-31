using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The home loan's page and its setup form, against a real PostgreSQL database, on 15 January of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class BudgetHomeLoanPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task WithoutALoanThePageOffersTheSetupForm()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddUnitAsync();

        IHtmlDocument page = await setup.PageAsync();

        IElement form = page.ByTestId("home-loan-form");
        ItShouldStartWithTheLastMonthThatIsOver();
        ItShouldShowTheRateWithTheWayToSettings();
        ItShouldOfferEachLineNewAndTheOnesTheBudgetHas();
        ItShouldStartWithTheMemberWhoIsSignedInAsThePayer();
        form.TextContent.ShouldContain("Use the balance after that month's debit order.");
        form.ByTestId("home-loan-lines-hint").TextContent.ShouldContain("the amounts typed on it are removed");
        form.FindByTestId("home-loan-category").ShouldBeNull();
        form.FindByTestId("home-loan-rental").ShouldNotBeNull();
        page.FindByTestId("home-loan-remove").ShouldBeNull();

        void ItShouldStartWithTheLastMonthThatIsOver()
        {
            IHtmlSelectElement months = (IHtmlSelectElement)form.ByTestId("home-loan-month-select");
            months.Options.Select(option => option.Text).ShouldBe([$"December {setup.Year - 1}", $"January {setup.Year}"]);
            months.Value.ShouldBe($"{setup.Year - 1}-12");
        }

        void ItShouldShowTheRateWithTheWayToSettings()
        {
            form.ByTestId("home-loan-rate").TextContent.ShouldContain($"10.50%, since 1 June {setup.Year - 1}");
            form.ByTestId("home-loan-settings").GetAttribute("href").ShouldBe("/settings/global-variables");
        }

        void ItShouldOfferEachLineNewAndTheOnesTheBudgetHas()
        {
            Options("home-loan-interest").ShouldBe(["A new line", "House > Bond", "House > Rates"]);
            Options("home-loan-monthlyFee").ShouldBe(["A new line", "None", "House > Bond", "House > Rates"]);
        }

        void ItShouldStartWithTheMemberWhoIsSignedInAsThePayer() =>
            ((IHtmlSelectElement)form.ByTestId("adjust-payer")).Value.ShouldNotBeEmpty();

        string[] Options(string select) => [.. ((IHtmlSelectElement)form.ByTestId(select)).Options.Select(option => option.Text)];
    }

    [Test]
    public async Task SettingTheLoanUpPlansItsLinesAndShowsItsPage()
    {
        await using Setup setup = await SetupAsync();

        HttpResponseMessage response = await setup.SaveAsync(setup.Form());
        IHtmlDocument page = await setup.PageAsync();
        PlanDto plan = await setup.Client.PlanAsync(setup.Year);
        IHtmlDocument grid = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&open=all", Cancellation)).DocumentAsync();

        ItShouldGoToThePage();
        ItShouldShowWhatIsOwed();
        ItShouldListTheMonths();
        ItShouldPlanTheLinesUnderACategoryOfTheirOwn();
        ItShouldMarkTheLinesInTheGridAndLinkToThePage();

        void ItShouldGoToThePage()
        {
            using JsonDocument location = JsonDocument.Parse(response.Headers.GetValues("HX-Location").Single());
            location.RootElement.GetProperty("path").GetString().ShouldBe(setup.Budget.Url);
            page.DocumentElement.TextContent.ShouldContain("The home loan is set up.");
        }

        void ItShouldShowWhatIsOwed()
        {
            string figures = page.ByTestId("home-loan-figures").Text();
            figures.ShouldContain($"You owe, at the end of December {setup.Year - 1}");
            figures.ShouldContain(MoneyFormat.WholeRand(1_000_000m));
            figures.ShouldContain($"Interest rate, since 1 June {setup.Year - 1}");
            figures.ShouldContain("10.50%");
            figures.ShouldContain(MoneyFormat.WholeRand(9_983.80m));
            figures.ShouldContain("240 months left");
            figures.ShouldContain($"Until December {setup.Year + 19}");
        }

        void ItShouldListTheMonths()
        {
            IElement[] months = [.. page.QuerySelectorAll("[data-testid='home-loan-month']")];
            months.Length.ShouldBe(12);
            months[0].Children.Select(cell => cell.TextContent.Trim()).ShouldBe(
                ["January", MoneyFormat.WholeRand(8_917.81m), MoneyFormat.WholeRand(1_065.99m), MoneyFormat.WholeRand(998_934.01m)]);
        }

        void ItShouldPlanTheLinesUnderACategoryOfTheirOwn()
        {
            Guid top = plan.Categories.Single(category => category.Name == "Home loan").Id;
            plan.Categories.Where(category => category.ParentId == top).SelectMany(category => category.Lines).Select(line => (line.Name, line.Months[0])).ShouldBe(
                [("Interest", 8_917.81m), ("Capital", 1_065.99m), ("Homeowner's insurance", 1_000m), ("Bank's monthly fee", 69m)], ignoreOrder: true);
        }

        void ItShouldMarkTheLinesInTheGridAndLinkToThePage()
        {
            IElement interest = grid.QuerySelectorAll("[data-testid='budget-line-row']")
                .Single(row => row.ByTestId("budget-line-name").TextContent.Contains("Interest", StringComparison.Ordinal));
            interest.QuerySelectorAll("[data-testid='budget-line-layers']").Select(letters => letters.TextContent.Trim()).ShouldBe(Enumerable.Repeat("L", 12));
            interest.FindByTestId("budget-line-note").ShouldBeNull();
            grid.QuerySelectorAll("[data-testid='budget-line-home-loan']").Length.ShouldBe(4);
            grid.QuerySelectorAll("[data-testid='budget-line-home-loan']").ShouldAllBe(link => link.GetAttribute("href") == setup.Budget.Url);
            grid.ByTestId("budget-rail-home-loan").GetAttribute("href").ShouldBe(setup.Budget.Url);
        }
    }

    [Test]
    public async Task ALineTheBudgetHasIsUsedAndTheCategoryFormLeavesItsAmountAlone()
    {
        await using Setup setup = await SetupAsync();
        Dictionary<string, string> typed = setup.Form();
        typed["capital"] = setup.Budget.Bond.ToString();

        await setup.SaveAsync(typed);
        PlanDto plan = await setup.Client.PlanAsync(setup.Year);
        IHtmlDocument form = await (await setup.Client.HtmxAsync(
            HttpMethod.Get, $"/budgets/{setup.Year}/categories/{setup.Budget.House}/commits/form?year={setup.Year}")).DocumentAsync();

        Line(plan, "Bond").Months[0].ShouldBe(1_065.99m);
        form.DocumentElement.TextContent.ShouldContain("Worked out by the home loan");
        form.QuerySelectorAll("[data-testid='plan-line']").Length.ShouldBe(2);
    }

    [Test]
    public async Task TheRentalViewAndTheTaxYearCountOnlyTheShareOfTheInterestAndTheInsuranceOnTheHouse()
    {
        await using Setup setup = await SetupAsync();
        RentalUnitDto unit = await setup.AddUnitAsync();
        Dictionary<string, string> typed = setup.Form();
        typed["rentalUnitId"] = unit.Id.ToString();
        typed["rentalPercent"] = "30";

        await setup.SaveAsync(typed);
        PlanDto plan = await setup.Client.PlanAsync(setup.Year);
        IHtmlDocument view = await (await setup.Client.GetAsync($"/budgets?year={setup.Year}&view=rental:{unit.Id}&open=all", Cancellation)).DocumentAsync();
        RentalTaxYearDto taxYear = (await setup.Client.GetFromJsonAsync<RentalTaxYearDto>(
            $"/api/rental-units/{unit.Id}/tax-years/{setup.Year}", Json, Cancellation)).ShouldNotBeNull();

        IReadOnlyList<decimal> interest = Line(plan, "Interest").Months;
        ItShouldShowOnlyTheTwoSharesInTheView();
        ItShouldTakeOnlyTheTwoSharesOffTheTaxYear();

        void ItShouldShowOnlyTheTwoSharesInTheView()
        {
            IElement[] rows = [.. view.QuerySelectorAll("[data-testid='budget-line-row']")];
            rows.Select(row => row.ByTestId("budget-line-name").TextContent.Trim()).ShouldBe(["Interest", "Homeowner's insurance"], ignoreOrder: true);
            rows.Single(row => row.TextContent.Contains("Interest", StringComparison.Ordinal))
                .QuerySelector("[data-testid='budget-line-amount']")!.TextContent.ShouldContain(MoneyFormat.Rand(Share(8_917.81m)));
        }

        void ItShouldTakeOnlyTheTwoSharesOffTheTaxYear() =>
            taxYear.Months.Take(10).Select(month => month.Amount).ShouldBe([.. interest.Skip(2).Select(amount => -(Share(amount) + 300m))]);

        static decimal Share(decimal amount) => amount * 0.3m;
    }

    [Test]
    public async Task WithoutARateThereIsOnlyTheWayToSettings()
    {
        await using Setup setup = await SetupAsync();
        await GlobalVariablesInTests.ClearAsync(setup.Services);

        IHtmlDocument page = await setup.PageAsync();
        HttpResponseMessage save = await setup.SaveAsync(setup.Form());

        page.FindByTestId("home-loan-form").ShouldBeNull();
        page.ByTestId("home-loan-no-rate").ByTestId("home-loan-settings").GetAttribute("href").ShouldBe("/settings/global-variables");
        save.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        await setup.ShouldHaveNoLoanAsync();
    }

    [Test]
    public async Task ARateThatOnlyCountsLaterIsRefusedWithTheDateItIsNeeded()
    {
        await using Setup setup = await SetupAsync();
        await GlobalVariablesInTests.ClearAsync(setup.Services);
        await GlobalVariablesInTests.AddInterestAsync(setup.Services, 10m, new DateOnly(setup.Year, 6, 1));

        HttpResponseMessage save = await setup.SaveAsync(setup.Form());
        IHtmlDocument form = await save.DocumentAsync();

        save.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.ByTestId("home-loan-rate").TextContent.ShouldContain($"None on 1 January {setup.Year}");
        form.ByTestId("home-loan-rate-error").TextContent.ShouldContain($"There is no interest rate that counts on 1 January {setup.Year}.");
        await setup.ShouldHaveNoLoanAsync();
    }

    [Test]
    [Arguments("owed", "nothing", "Enter what you owe in rand")]
    [Arguments("owed", "0", "Enter what you owe in rand")]
    [Arguments("owedAtEndOf", "", "Choose a month.")]
    [Arguments("monthsLeft", "0", "Enter the months left")]
    [Arguments("monthsLeft", "20 years", "Enter the months left")]
    [Arguments("interest", "", "Choose a line.")]
    [Arguments("interest", "rates-line", "Choose a line.")]
    [Arguments("homeownersInsuranceAmount", "-5", "Enter an amount in rand")]
    [Arguments("payerPercent", "60", "100")]
    [Arguments("rentalPercent", "130", "Enter a percentage from 0 to 100.")]
    [Arguments("rentalPercent", "30", "Choose the rental unit that carries the share.")]
    public async Task WhatIsTypedWrongComesBackWithItsMessage(string field, string value, string message)
    {
        await using Setup setup = await SetupAsync();
        await setup.AddUnitAsync();
        Dictionary<string, string> typed = setup.Form();
        typed[field] = value;

        HttpResponseMessage save = await setup.SaveAsync(typed);
        IHtmlDocument form = await save.DocumentAsync();

        save.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        form.QuerySelectorAll("[role='alert'], .mnl-form-field__error").Select(error => error.TextContent)
            .ShouldContain(text => text.Contains(message, StringComparison.Ordinal), form.Body!.InnerHtml);
        form.ByTestId("home-loan-months-left").GetAttribute("value").ShouldBe(typed["monthsLeft"]);
        await setup.ShouldHaveNoLoanAsync();
    }

    [Test]
    public async Task OneLineForTwoThingsAndAMonthThatIsStillToComeAreRefusedByTheirFields()
    {
        await using Setup setup = await SetupAsync();
        Dictionary<string, string> twice = setup.Form();
        twice["interest"] = twice["capital"] = setup.Budget.Bond.ToString();
        Dictionary<string, string> later = setup.Form();
        later["owedAtEndOf"] = $"{setup.Year}-06";

        IHtmlDocument first = await (await setup.SaveAsync(twice)).DocumentAsync();
        IHtmlDocument second = await (await setup.SaveAsync(later)).DocumentAsync();

        ((IHtmlSelectElement)first.ByTestId("home-loan-interest")).Value.ShouldBe(setup.Budget.Bond.ToString());
        new[] { "home-loan-interest", "home-loan-capital" }.ShouldContain(id => first.ByTestId(id).GetAttribute("aria-invalid") == "true");
        second.ByTestId("home-loan-month-select").GetAttribute("aria-invalid").ShouldBe("true");
        await setup.ShouldHaveNoLoanAsync();
    }

    [Test]
    public async Task ACategoryNameThatIsTakenAsksForAnother()
    {
        await using Setup setup = await SetupAsync();
        await setup.AddHomeLoanCategoryAsync();

        IHtmlDocument asked = await (await setup.SaveAsync(setup.Form())).DocumentAsync();
        Dictionary<string, string> typed = setup.Form();
        typed["categoryName"] = "Bond account";
        HttpResponseMessage saved = await setup.SaveAsync(typed);
        PlanDto plan = await setup.Client.PlanAsync(setup.Year);

        asked.ByTestId("home-loan-category").GetAttribute("aria-invalid").ShouldBe("true");
        asked.Body!.TextContent.ShouldContain("Give another name.");
        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Guid top = plan.Categories.Single(category => category.Name == "Bond account").Id;
        plan.Categories.Where(category => category.ParentId == top).Sum(category => category.Lines.Count).ShouldBe(4);
    }

    [Test]
    public async Task ASecondLoanIsRefused()
    {
        await using Setup setup = await SetupAsync();
        await setup.SaveAsync(setup.Form());
        Dictionary<string, string> typed = setup.Form();
        typed["owed"] = "5 000";

        await setup.SaveAsync(typed);
        IHtmlDocument page = await setup.PageAsync();

        page.DocumentElement.TextContent.ShouldContain("already has a home loan");
        page.ByTestId("home-loan-figures").Text().ShouldContain(MoneyFormat.WholeRand(1_000_000m));
    }

    [Test]
    public async Task RemovingTheLoanAsksFirstAndKeepsItsLines()
    {
        await using Setup setup = await SetupAsync();
        await setup.SaveAsync(setup.Form());

        IElement remove = (await setup.PageAsync()).ByTestId("home-loan-remove");
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Post, remove.GetAttribute("hx-post")!);
        HttpResponseMessage again = await setup.Client.HtmxAsync(HttpMethod.Post, $"{setup.Budget.Url}/remove");
        PlanDto plan = await setup.Client.PlanAsync(setup.Year);

        remove.GetAttribute("hx-confirm").ShouldNotBeNull().ShouldContain("Its lines stay");
        removed.Headers.Contains("HX-Location").ShouldBeTrue();
        again.Triggers().ShouldContain("error");
        Line(plan, "Interest").Months[0].ShouldBe(8_917.81m);
        await setup.ShouldHaveNoLoanAsync();
    }

    [Test]
    public async Task AViewerSeesTheLoanAndCanChangeNothing()
    {
        await using Setup setup = await SetupAsync();
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(setup.Year), role: "Menlo.Reader");
        using HttpClient reader = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument without = await (await reader.GetAsync(setup.Budget.Url, Cancellation)).DocumentAsync();
        HttpResponseMessage save = await reader.HtmxAsync(HttpMethod.Post, setup.Budget.Url, setup.Form());
        await setup.SaveAsync(setup.Form());
        IHtmlDocument with = await (await reader.GetAsync(setup.Budget.Url, Cancellation)).DocumentAsync();
        HttpResponseMessage remove = await reader.HtmxAsync(HttpMethod.Post, $"{setup.Budget.Url}/remove");
        HttpResponseMessage withdraw = await reader.HtmxAsync(HttpMethod.Post, $"{setup.Budget.Url}/withdrawals", new Dictionary<string, string>());
        HttpResponseMessage takeBack = await reader.HtmxAsync(HttpMethod.Post, $"{setup.Budget.Url}/withdrawals/{Guid.NewGuid()}/remove");

        without.ByTestId("home-loan-empty").TextContent.ShouldContain($"The {setup.Year} budget has no home loan.");
        without.FindByTestId("home-loan-form").ShouldBeNull();
        save.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        with.QuerySelectorAll("[data-testid='home-loan-month']").Length.ShouldBe(12);
        with.FindByTestId("home-loan-remove").ShouldBeNull();
        with.FindByTestId("home-loan-withdrawal-add").ShouldBeNull();
        remove.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        withdraw.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        takeBack.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task TheAdjustPanelOfALineTheLoanWorksOutOffersOnlyWhatCanChangeIt()
    {
        await using Setup setup = await SetupAsync();
        await setup.SaveAsync(setup.Form());
        PlanDto plan = await setup.Client.PlanAsync(setup.Year);

        IHtmlDocument panel = await (await setup.Client.HtmxAsync(
            HttpMethod.Get, $"/budgets/{setup.Year}/lines/{Line(plan, "Interest").Id}/adjust")).DocumentAsync();

        panel.Body!.TextContent.ShouldContain("The home loan works out its amount.");
        panel.QuerySelectorAll("[data-testid^='adjust-action-']")
            .Select(action => action.GetAttribute("data-testid")!["adjust-action-".Length..])
            .ShouldBe(["one-month", "payers", "triggered-payers", "rental-share", "triggered-rental-share"]);
    }

    [Test]
    public async Task AYearWithoutABudgetIsNotFoundAndAYearThatIsOverSaysSo()
    {
        await using Setup setup = await SetupAsync();
        await using PostgresTestWebApplicationFactory later = fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(setup.Year + 1));
        using HttpClient client = await later.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int none = TestYears.Next();

        IHtmlDocument over = await (await client.GetAsync(setup.Budget.Url, Cancellation)).DocumentAsync();

        over.ByTestId("home-loan-empty").TextContent.ShouldContain($"{setup.Year} is over");
        (await client.GetAsync($"/budgets/{none}/home-loan", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.HtmxAsync(HttpMethod.Post, $"/budgets/{none}/home-loan", setup.Form())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task LaterInTheYearThePageShowsWhatIsOwedAfterTheMonthsThatAreOver()
    {
        await using Setup setup = await SetupAsync();
        await setup.SaveAsync(setup.Form());
        await GlobalVariablesInTests.ClearAsync(setup.Services);
        await using PostgresTestWebApplicationFactory march = fixture.CreateFactory(BudgetOn, new DateTimeOffset(setup.Year, 3, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await march.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        string figures = (await (await client.GetAsync(setup.Budget.Url, Cancellation)).DocumentAsync()).ByTestId("home-loan-figures").Text();

        figures.ShouldContain($"You owe, at the end of February {setup.Year}");
        figures.ShouldContain($"Repayment in March {setup.Year}");
        figures.ShouldContain("238 months left");
    }

    [Test]
    public async Task ALoanThatIsPaidOffDuringTheYearSaysSoOnceItIs()
    {
        await using Setup setup = await SetupAsync();
        Dictionary<string, string> typed = setup.Form();
        typed["monthsLeft"] = "2";
        await setup.SaveAsync(typed);
        await using PostgresTestWebApplicationFactory april = fixture.CreateFactory(BudgetOn, new DateTimeOffset(setup.Year, 4, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await april.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument before = await setup.PageAsync();
        IHtmlDocument after = await (await client.GetAsync(setup.Budget.Url, Cancellation)).DocumentAsync();

        before.ByTestId("home-loan-figures").Text().ShouldContain("2 months left");
        after.ByTestId("home-loan-note").TextContent.ShouldContain("The home loan is paid off.");
        after.ByTestId("home-loan-figures").Text().ShouldNotContain("left");
    }

    [Test]
    public async Task ALoanOwedAtTheEndOfDecemberIsPlannedFromTheNextYear()
    {
        await using Setup setup = await SetupAsync();
        await using PostgresTestWebApplicationFactory december = fixture.CreateFactory(BudgetOn, new DateTimeOffset(setup.Year, 12, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await december.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Dictionary<string, string> typed = setup.Form();
        typed["owedAtEndOf"] = $"{setup.Year}-12";

        (await client.HtmxAsync(HttpMethod.Post, setup.Budget.Url, typed)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        IHtmlDocument page = await (await client.GetAsync(setup.Budget.Url, Cancellation)).DocumentAsync();

        page.ByTestId("home-loan-note").TextContent.ShouldContain($"planned from January {setup.Year + 1}");
        page.FindByTestId("home-loan-months").ShouldBeNull();
    }

    [Test]
    public async Task AWithdrawalIsAddedListedAndRemovedAndTheMessagesSayTheNewRepayment()
    {
        await using Setup setup = await SetupAsync();
        await setup.SaveAsync(setup.Form(extraPayments: true));
        Guid extra = Line(await setup.Client.PlanAsync(setup.Year), "Extra payments").Id;
        (await setup.Client.PostAsJsonAsync(
            $"/api/budgets/{setup.Year}/payments",
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(setup.Year, 1, 12), 1_500m, setup.Budget.Member, null, [new PaymentSplitRequest(extra, null, 1_500m)]),
            Cancellation)).EnsureSuccessStatusCode();

        IElement empty = (await setup.PageAsync()).ByTestId("home-loan-movements");
        IHtmlDocument panel = await (await setup.Client.HtmxAsync(HttpMethod.Get, empty.QuerySelector("[data-testid='home-loan-withdrawal-add']")!.GetAttribute("hx-get")!)).DocumentAsync();
        IElement form = panel.ByTestId("home-loan-withdrawal-form");
        HttpResponseMessage added = await setup.Client.HtmxAsync(
            HttpMethod.Post, form.GetAttribute("hx-post")!, new Dictionary<string, string> { ["date"] = $"{setup.Year}-01-10", ["amount"] = "20 000" });
        IHtmlDocument page = await setup.PageAsync();
        IElement[] movements = [.. page.QuerySelectorAll("[data-testid='home-loan-movement']")];
        IElement remove = movements[0].QuerySelector("[data-testid='home-loan-withdrawal-remove']")!;
        HttpResponseMessage removed = await setup.Client.HtmxAsync(HttpMethod.Post, remove.GetAttribute("hx-post")!);
        IHtmlDocument after = await setup.PageAsync();
        await setup.Client.HtmxAsync(HttpMethod.Post, remove.GetAttribute("hx-post")!);
        IHtmlDocument gone = await setup.PageAsync();

        ItShouldLinkToTheLine();
        ItShouldSayWhatToDoOnTheStatement();
        added.Headers.Contains("HX-Location").ShouldBeTrue();
        ItShouldListBothByDate();
        page.ByTestId("home-loan-remove").GetAttribute("hx-confirm").ShouldNotBeNull().ShouldContain("Its withdrawals are deleted.");
        page.Body!.TextContent.ShouldMatch(@"Withdrawal added\. Your home loan repayment is planned at R\s10\s172 from February\. That is R\s202 a month more\.");
        removed.Headers.Contains("HX-Location").ShouldBeTrue();
        after.QuerySelectorAll("[data-testid='home-loan-movement']").ShouldHaveSingleItem();
        after.Body!.TextContent.ShouldContain("Withdrawal removed. Your home loan repayment is planned at");
        gone.Body!.TextContent.ShouldContain("That withdrawal has gone.");

        void ItShouldLinkToTheLine() =>
            empty.QuerySelector("[data-testid='home-loan-extra-line']")!.GetAttribute("href").ShouldNotBeNull().ShouldEndWith($"#line-{extra}");

        void ItShouldSayWhatToDoOnTheStatement()
        {
            form.ByTestId("home-loan-withdrawal-statement").TextContent.ShouldContain("On your statement, mark this row as Not a payment. It isn't income.");
            form.ByTestId("home-loan-withdrawal-date").GetAttribute("value").ShouldBe($"{setup.Year}-01-15");
        }

        void ItShouldListBothByDate()
        {
            movements.Select(movement => movement.ByTestId("home-loan-movement-amount").TextContent).ShouldBe([MoneyFormat.Rand(20_000m), MoneyFormat.Rand(1_500m)]);
            movements[0].TextContent.ShouldContain($"10 January {setup.Year}");
            movements[1].TextContent.ShouldContain("Extra payment");
            movements[1].QuerySelector("[data-testid='home-loan-withdrawal-remove']").ShouldBeNull();
        }
    }

    [Test]
    [Arguments("", "20 000", "Give the date it was drawn.")]
    [Arguments("01-16", "20 000", "Give a date from 1 January")]
    [Arguments("01-10", "0", "Enter an amount above R 0")]
    [Arguments("01-10", "lots", "Enter an amount above R 0")]
    public async Task AWithdrawalTypedWrongComesBackWithItsMessage(string day, string amount, string message)
    {
        await using Setup setup = await SetupAsync();
        await setup.SaveAsync(setup.Form());

        HttpResponseMessage response = await setup.Client.HtmxAsync(
            HttpMethod.Post,
            $"{setup.Budget.Url}/withdrawals",
            new Dictionary<string, string> { ["date"] = day.Length == 0 ? "" : $"{setup.Year}-{day}", ["amount"] = amount });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        IElement form = (await response.DocumentAsync()).ByTestId("home-loan-withdrawal-form");
        form.TextContent.ShouldContain(message);
        form.ByTestId("home-loan-withdrawal-amount").GetAttribute("value").ShouldBe(amount);
        IHtmlDocument page = await setup.PageAsync();
        page.FindByTestId("home-loan-movements-empty").ShouldNotBeNull();
        page.FindByTestId("home-loan-extra-line").ShouldBeNull();
    }

    [Test]
    public async Task ALoanThatHasNotStartedTakesNoWithdrawal()
    {
        await using Setup setup = await SetupAsync();
        Dictionary<string, string> typed = setup.Form();
        typed["owedAtEndOf"] = $"{setup.Year}-01";
        HttpResponseMessage without = await setup.Client.HtmxAsync(
            HttpMethod.Post, $"{setup.Budget.Url}/withdrawals", new Dictionary<string, string> { ["date"] = $"{setup.Year}-01-10", ["amount"] = "100" });
        await setup.SaveAsync(typed);

        IHtmlDocument page = await setup.PageAsync();
        HttpResponseMessage panel = await setup.Client.HtmxAsync(HttpMethod.Get, $"{setup.Budget.Url}/withdrawals/new");

        without.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        page.FindByTestId("home-loan-withdrawal-add").ShouldBeNull();
        panel.Triggers().ShouldContain("Reload the page to see why.");
    }

    private static PlanLineDto Line(PlanDto plan, string name) =>
        plan.Categories.SelectMany(category => category.Lines).Single(line => line.Name == name);

    private async Task<Setup> SetupAsync()
    {
        int year = TestYears.NextWithTheYearAfter();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(year));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        return new Setup(factory, client, await HomeLoanInTests.CreateAsync(factory.Services, year));
    }

    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, HomeLoanBudget budget) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public IServiceProvider Services => factory.Services;

        public HomeLoanBudget Budget => budget;

        public int Year => budget.Year;

        public Dictionary<string, string> Form(bool extraPayments = false) =>
            new(HomeLoanInTests.Form(budget)) { ["extraPayments"] = extraPayments ? "new" : "" };

        public async Task<IHtmlDocument> PageAsync() => await (await client.GetAsync(budget.Url, Cancellation)).DocumentAsync();

        public Task<HttpResponseMessage> SaveAsync(Dictionary<string, string> form) => client.HtmxAsync(HttpMethod.Post, budget.Url, form);

        public async Task<RentalUnitDto> AddUnitAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<RentalUnitHandlers>().CreateAsync($"Cottage {Guid.NewGuid():N}", Cancellation)).Value;
        }

        public async Task AddHomeLoanCategoryAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            CategoryDto category = (await scope.ServiceProvider.GetRequiredService<BudgetHandlers>().AddCategoryAsync(Year, "Home loan", null, Cancellation)).Value;
            (await scope.ServiceProvider.GetRequiredService<BudgetLineHandlers>().AddLineAsync(
                Year,
                new AddLineRequest(category.Id, "Valuation", LineDirection.Expense, LineType.Fixed, [new PayerDto(budget.Member, 100)], new BeneficiaryDto(Household: true)),
                Cancellation)).IsSuccess.ShouldBeTrue();
        }

        public async Task ShouldHaveNoLoanAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            (await scope.ServiceProvider.GetRequiredService<BudgetHomeLoanHandlers>().GetAsync(Year, Cancellation)).ShouldNotBeNull().Loan.ShouldBeNull();
        }

        public async ValueTask DisposeAsync()
        {
            await GlobalVariablesInTests.ClearAsync(factory.Services);
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
