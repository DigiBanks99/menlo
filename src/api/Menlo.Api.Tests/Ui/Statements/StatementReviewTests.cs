using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Statements;
using Menlo.Lib.Budget.Entities;
using System.Net;

namespace Menlo.Api.Tests.Ui.Statements;

/// <summary>
/// Reviewing a statement and recording its rows, against a real PostgreSQL database and with made-up statements.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class StatementReviewTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ConfirmingRecordsPaymentsAndTheActualsFollow()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string url = await home.UploadAsync(home.Cheque()
            .Row("02 Mar", "Corner Shop", "250.00")
            .Row("03 Mar", "Bakery", "60.00")
            .Row("04 Mar", "Market", "100.00")
            .Row("05 Mar", "Acme Pay", "9,000.00Cr")
            .Row("06 Mar", "Corner Shop Refund", "50.00Cr")
            .Row("07 Mar", "Bus Stop", "30.00"));

        await home.PutOnAsync(url, 1, home.Groceries);
        await home.ChooseAsync(url, 2, null, ("editing", "true"), ("what", "payment"), ("note", "Bread and fuel"),
            ("split-target", $"line:{home.Groceries}"), ("split-amount", "40"), ("split-target", $"line:{home.Transport}"), ("split-amount", "20"));
        await home.ChooseAsync(url, 3, null, ("what", "payment"), ("split-target", $"category:{home.Food}"));
        await home.PutOnAsync(url, 4, home.Salary);
        await home.ChooseAsync(url, 5, null, ("editing", "true"), ("what", "payment"), ("kind", "Refund"), ("note", ""), ("split-target", $"line:{home.Groceries}"));
        IHtmlDocument ready = await home.PageAsync(url);
        HttpResponseMessage confirmed = await home.ConfirmAsync(url, ready);
        IHtmlDocument after = await home.PageAsync(url);
        IHtmlDocument decided = await home.PageAsync($"{url}?show=decided");
        IReadOnlyList<MonthPaymentDto> groceries = await home.PaymentsAsync(home.Groceries);
        PlanDto plan = await home.PlanAsync();

        ItShouldSayWhatConfirmWillDo();
        ItShouldSayWhatWasDone();
        ItShouldRecordEachKindOfPayment();
        ItShouldMoveTheActuals();
        ItShouldKeepTheRowWithNoLine();
        ItShouldListWhatWasDecided();

        void ItShouldSayWhatConfirmWillDo()
        {
            ready.ByTestId("statement-confirm").TextContent.Trim().ShouldBe("Record 5 payments");
            ready.ByTestId("statement-left").TextContent.ShouldBe("1 row still needs you and stays here.");
            StatementHousehold.OutcomesOf(ready).ShouldBe(
            [
                "Food · Groceries", "Food · Groceries and Travel · Transport", "Food (unsorted)", "Pay · Salary", "Food · Groceries, as a refund", null
            ]);
            ready.QuerySelectorAll("[data-testid='statement-row-note']").Select(note => note.TextContent).ShouldBe(["Note: Bread and fuel"]);
        }

        void ItShouldSayWhatWasDone()
        {
            confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            confirmed.Triggers().ShouldContain("5 payments recorded.");
            confirmed.Triggers().ShouldContain("statement-changed");
        }

        void ItShouldRecordEachKindOfPayment()
        {
            groceries.Select(payment => (payment.Date.Day, payment.Kind, payment.SplitAmount, payment.PaymentAmount, payment.Note, payment.MemberId)).ShouldBe(
            [
                (2, PaymentKind.ExpensePayment, 250m, 250m, "Corner Shop", home.Member),
                (3, PaymentKind.ExpensePayment, 40m, 60m, "Bread and fuel", home.Member),
                (6, PaymentKind.Refund, 50m, 50m, null, home.Member)
            ]);
        }

        void ItShouldMoveTheActuals()
        {
            ActualOf(home.Groceries).ShouldBe(240m);
            ActualOf(home.Transport).ShouldBe(20m);
            ActualOf(home.Salary).ShouldBe(9000m);
            plan.Categories.Single(category => category.Id == home.Food).Unsorted![2].ShouldBe(100m);
        }

        void ItShouldKeepTheRowWithNoLine()
        {
            after.FindByTestId("statement-finished").ShouldBeNull();
            after.QuerySelectorAll("[data-testid='statement-row']").Single().TextContent.ShouldContain("Bus Stop");
            after.FindByTestId("statement-confirm").ShouldBeNull();
            after.FindByTestId("statement-discard").ShouldBeNull();
        }

        void ItShouldListWhatWasDecided()
        {
            decided.ByTestId("statement-done").TextContent.ShouldBe("5 payments recorded.");
            StatementHousehold.OutcomesOf(decided).Length.ShouldBe(5);
            decided.FindByTestId("statement-row-change").ShouldBeNull();
        }

        decimal? ActualOf(Guid line) => plan.Categories.SelectMany(category => category.Lines).Single(l => l.Id == line).Actuals![2];
    }

    [Test]
    public async Task AMerchantConfirmedOnALineGetsItOnTheNextStatement()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string first = await home.UploadAsync(home.Cheque()
            .Row("02 Mar", "Corner Shop 0012", "250.00")
            .Row("03 Mar", "Bakery", "60.00")
            .Row("04 Mar", "Own Savings", "500.00")
            .Row("05 Mar", "Market", "90.00"));
        await home.PutOnAsync(first, 1, home.Groceries);
        await home.ChooseAsync(first, 2, null, ("editing", "true"), ("what", "payment"),
            ("split-target", $"line:{home.Groceries}"), ("split-amount", "40"), ("split-target", $"line:{home.Transport}"), ("split-amount", "20"));
        await home.ChooseAsync(first, 3, null, ("what", "not-a-payment"));
        await home.ChooseAsync(first, 4, null, ("what", "payment"), ("split-target", $"category:{home.Food}"));
        (await home.ConfirmAsync(first)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await home.TypeInAsync(home.Transport, new DateOnly(home.Year, 1, 10), 30m, "bus stop");

        TestStatement Next(string month, int year) => home.Cheque(month, year)
            .Row("02 " + month[..3], "CORNER SHOP 0099", "10.00")
            .Row("03 " + month[..3], "Bakery", "11.00")
            .Row("04 " + month[..3], "Own Savings", "12.00")
            .Row("05 " + month[..3], "Market", "13.00")
            .Row("06 " + month[..3], "Bus Stop #4", "14.00")
            .Row("07 " + month[..3], "Corner Shop", "15.00Cr")
            .Row("08 " + month[..3], "Bookshop", "16.00");

        string?[] expected = ["Food · Groceries", null, "Not a payment", "Food (unsorted)", "Travel · Transport", null, null];
        string sameYear = await home.UploadAsync(Next("April", home.Year));
        await home.PostAsync<BudgetDto>($"/api/budgets/{home.Year}/copy", new { });
        string nextYear = await home.UploadAsync(Next("February", home.Year + 1));
        IHtmlDocument copied = await home.PageAsync(nextYear);

        (await home.OutcomesAsync(sameYear)).ShouldBe(expected);
        StatementHousehold.OutcomesOf(copied).ShouldBe(expected);
        copied.QuerySelectorAll("[data-testid='statement-row-why']").Select(why => why.TextContent.Trim()).Distinct().ShouldBe(["Same as last time"]);
        (await home.ConfirmAsync(nextYear, copied)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Test]
    public async Task ATypedPaymentIsMatchedWithinThreeDaysAndStaysAsItIs()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        PaymentDto typed = await home.TypeInAsync(home.Groceries, new DateOnly(home.Year, 3, 5), 250m, "Weekly shop");
        await home.TypeInAsync(home.Groceries, new DateOnly(home.Year, 3, 6), 80m, "Four days before");
        await home.TypeInAsync(home.Groceries, new DateOnly(home.Year, 3, 12), 70m, "The other way", PaymentKind.Refund);
        string url = await home.UploadAsync(home.Cheque()
            .Row("08 Mar", "Corner Shop", "250.00")
            .Row("10 Mar", "Bakery", "80.00")
            .Row("12 Mar", "Market", "70.00"));

        IHtmlDocument review = await home.PageAsync(url);
        HttpResponseMessage confirmed = await home.ConfirmAsync(url, review);
        IReadOnlyList<MonthPaymentDto> payments = await home.PaymentsAsync(home.Groceries);
        IHtmlDocument decided = await home.PageAsync($"{url}?show=decided");
        string again = await home.UploadAsync(home.Card().Row("06 Mar", "Another Shop", "250.00"));
        string next = await home.UploadAsync(home.Cheque("April").Row("08 Apr", "Corner Shop", "33.00"));

        ItShouldProposeOnlyTheClosePaymentOfTheSameDirection();
        ItShouldLeaveOnePaymentUnchanged();
        ItShouldSayItWasMatched();
        (await home.OutcomesAsync(again)).ShouldBe([null], "a linked payment isn't offered again");
        (await home.OutcomesAsync(next)).ShouldBe(["Food · Groceries"], "the merchant follows the payment it was matched with");

        void ItShouldProposeOnlyTheClosePaymentOfTheSameDirection()
        {
            string?[] outcomes = StatementHousehold.OutcomesOf(review);
            outcomes[0]!.ShouldStartWith("Same as 5 Mar, ");
            outcomes[0]!.ShouldEndWith(", on Food · Groceries");
            outcomes[1..].ShouldBe([null, null]);
            review.ByTestId("statement-row-why").TextContent.Trim().ShouldBe("Already typed in");
            review.ByTestId("statement-confirm").TextContent.Trim().ShouldBe("Match 1");
        }

        void ItShouldLeaveOnePaymentUnchanged()
        {
            confirmed.Triggers().ShouldContain("1 matched.");
            payments.Count(payment => payment.PaymentAmount == 250m).ShouldBe(1);
            payments.Single(payment => payment.PaymentId == typed.Id).ShouldSatisfyAllConditions(
                payment => payment.Date.ShouldBe(typed.Date),
                payment => payment.Note.ShouldBe("Weekly shop"));
        }

        void ItShouldSayItWasMatched() => StatementHousehold.OutcomesOf(decided).ShouldBe(["Already typed in, on Food · Groceries"]);
    }

    [Test]
    public async Task SeveralPaymentsThatCouldMatchAreOfferedWithNonePicked()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await home.TypeInAsync(home.Transport, new DateOnly(home.Year, 3, 3), 45m, "Far");
        PaymentDto near = await home.TypeInAsync(home.Transport, new DateOnly(home.Year, 3, 5), 45m, "Near");
        string url = await home.UploadAsync(home.Cheque()
            .Row("05 Mar", "Bus Stop", "45.00")
            .Row("05 Mar", "Bus Stop", "45.00")
            .Row("05 Mar", "Bus Stop", "45.00"));

        IHtmlDocument review = await home.PageAsync(url);
        IElement first = review.QuerySelectorAll("[data-testid='statement-row']")[0];
        string[] offered = [.. first.QuerySelectorAll("[data-testid='statement-row-quick']").Select(button => button.TextContent.Trim())];
        HttpResponseMessage picked = await home.ChooseAsync(url, 1, null, ("what", $"same:{near.Id}"));
        IHtmlDocument after = await home.PageAsync(url);
        HttpResponseMessage taken = await home.ChooseAsync(url, 2, null, ("what", $"same:{near.Id}"));

        StatementHousehold.OutcomesOf(review).ShouldBe([null, null, null]);
        offered.Length.ShouldBe(3);
        offered[0].ShouldStartWith("Same as 5 Mar");
        offered[1].ShouldStartWith("Same as 3 Mar");
        offered[2].ShouldBe("Not a payment");
        picked.Triggers().ShouldContain("statement-changed", customMessage: "the other rows lose that payment, so the review loads again");
        StatementHousehold.OutcomesOf(after)[0]!.ShouldStartWith("Same as 5 Mar");
        StatementHousehold.OutcomesOf(after)[1]!.ShouldStartWith("Same as 3 Mar", customMessage: "one payment is left, so it is proposed, once");
        StatementHousehold.OutcomesOf(after)[2].ShouldBeNull();
        taken.Triggers().ShouldContain("matched with this row any more");
    }

    [Test]
    public async Task ACardRepaymentIsNotAPaymentOnEitherSide()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string cheque = await home.UploadAsync(home.Cheque().Row("10 Mar", "Card Repayment", "5,000.00").Row("11 Mar", "Bakery", "60.00"));
        string card = await home.UploadAsync(home.Card()
            .Row("13 Mar", "Payment Thank You", "5,000.00Cr")
            .Row("15 Mar", "Till Credit", "60.00Cr"));

        (await home.OutcomesAsync(cheque)).ShouldBe(["Not a payment", null]);
        IHtmlDocument side = await home.PageAsync(card);
        StatementHousehold.OutcomesOf(side).ShouldBe(["Not a payment", null]);
        side.ByTestId("statement-row-why").TextContent.Trim().ShouldBe("Between your own accounts");
        (await home.ConfirmAsync(card, side)).Triggers().ShouldContain("1 left out.");
        (await home.PaymentsAsync(home.Groceries)).ShouldBeEmpty();
    }

    [Test]
    public async Task RowsAnEarlierStatementHoldsAreNotOfferedAgain()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        TestStatement Fares(int count)
        {
            TestStatement statement = home.Cheque();
            for (int fare = 0; fare < count; fare++)
            {
                statement.Row("05 Mar", "Bus Stop", "45.00");
            }

            return statement;
        }

        string first = await home.UploadAsync(Fares(2));
        string second = await home.UploadAsync(Fares(3));
        string third = await home.UploadAsync(Fares(3));
        string card = await home.UploadAsync(home.Card().Row("05 Mar", "Bus Stop", "45.00"));
        IHtmlDocument overlapping = await home.PageAsync(second);
        IHtmlDocument nothingNew = await home.PageAsync(third);
        int offeredFirst = (await home.OutcomesAsync(first)).Length;
        int offeredOnCard = (await home.OutcomesAsync(card)).Length;
        (await home.Client.HtmxAsync(HttpMethod.Post, $"{first}/discard")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        int offeredSecondNow = (await home.OutcomesAsync(second)).Length;
        int offeredThirdNow = (await home.OutcomesAsync(third)).Length;

        offeredFirst.ShouldBe(2, "both fares are real");
        StatementHousehold.OutcomesOf(overlapping).Length.ShouldBe(1);
        overlapping.ByTestId("statement-done").TextContent.ShouldBe("2 imported before.");
        nothingNew.FindByTestId("statement-finished").ShouldNotBeNull();
        offeredOnCard.ShouldBe(1, "another account's row is another payment");
        offeredSecondNow.ShouldBe(3, "nothing holds them once the first statement is gone");
        offeredThirdNow.ShouldBe(0);
    }

    [Test]
    public async Task DiscardingAStatementLeavesRowsSetAsideThatAnotherOneStillHolds()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        TestStatement Covering(string first, string last) =>
            TestStatement.Cheque($"Statement Period : {first} {home.Year} to {last} {home.Year}").StartingAt(20_000m);
        string march = await home.UploadAsync(Covering("1 March", "20 March").Row("18 Mar", "Taxi", "20.00"));
        await home.UploadAsync(Covering("1 April", "28 April").Row("05 Apr", "Bakery", "60.00"));
        string between = await home.UploadAsync(Covering("15 March", "10 April").Row("18 Mar", "Taxi", "20.00").Row("05 Apr", "Bakery", "60.00"));
        int offeredBefore = (await home.OutcomesAsync(between)).Length;

        (await home.Client.HtmxAsync(HttpMethod.Post, $"{march}/discard")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        IHtmlDocument after = await home.PageAsync(between);
        offeredBefore.ShouldBe(0);
        after.QuerySelectorAll("[data-testid='statement-row']").Single().TextContent.ShouldContain("Taxi");
        after.ByTestId("statement-done").TextContent.ShouldBe("1 imported before.");
    }

    [Test]
    public async Task ARowWhosePaymentWasRemovedIsNotOfferedAgain()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string first = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00"));
        await home.PutOnAsync(first, 1, home.Groceries);
        await home.ConfirmAsync(first);
        Guid payment = (await home.PaymentsAsync(home.Groceries)).Single().PaymentId;
        (await home.Client.DeleteAsync($"/api/budgets/{home.Year}/payments/{payment}", Cancellation)).EnsureSuccessStatusCode();

        string again = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00"));

        (await home.PageAsync(again)).FindByTestId("statement-finished").ShouldNotBeNull();
        (await home.OutcomesAsync($"{first}?show=decided")).ShouldBe(["Food · Groceries"]);
    }

    [Test]
    public async Task ARowThatBreaksARuleStopsTheWholeConfirm()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid spare = (await home.PostAsync<CategoryDto>($"/api/budgets/{home.Year}/categories", new AddCategoryRequest("Spare"))).Id;
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Bus Stop", "30.00"));
        await home.PutOnAsync(url, 1, home.Groceries);
        await home.ChooseAsync(url, 2, null, ("what", "payment"), ("split-target", $"category:{spare}"));

        // The category now holds income, so an unsorted expense doesn't suit it any more
        await home.AddLineAsync(spare, "Rent received", LineDirection.Income);
        HttpResponseMessage refused = await home.ConfirmAsync(url);
        IHtmlDocument page = await refused.DocumentAsync();

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        page.ByTestId("statement-problem").TextContent.ShouldContain("Nothing was recorded");
        IElement[] rows = [.. page.QuerySelectorAll("[data-testid='statement-row']")];
        rows[0].TextContent.ShouldContain("Bus Stop", customMessage: "the row that broke the rule comes first");
        rows.Select(row => row.QuerySelector("[data-testid='statement-row-problem']") is not null).ShouldBe([true, false]);
        (await home.PaymentsAsync(home.Groceries)).ShouldBeEmpty();
        (await home.OutcomesAsync($"{url}?show=decided")).ShouldBeEmpty();
    }

    [Test]
    public async Task RowsInAYearWithNoBudgetWaitUntilItHasOne()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, withBudget: false);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Own Savings", "500.00"));

        IHtmlDocument waiting = await home.PageAsync(url);
        HttpResponseMessage left = await home.ChooseAsync(url, 2, null, ("what", "not-a-payment"));
        await home.AddBudgetAsync();
        await home.PutOnAsync(url, 1, home.Groceries);
        await home.ConfirmAsync(url);

        waiting.ByTestId("statement-row-problem").TextContent.ShouldBe($"{home.Year} has no budget yet. This row waits until it has one.");
        waiting.ByTestId("statement-budget-gap").TextContent.ShouldContain($"There is no {home.Year} budget yet, so 2 rows have nowhere to go.");
        waiting.FindByTestId("statement-row-line").ShouldBeNull();
        waiting.FindByTestId("statement-confirm").ShouldBeNull();
        left.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await home.PaymentsAsync(home.Groceries)).Count.ShouldBe(1);
        (await home.PageAsync(url)).FindByTestId("statement-finished").ShouldNotBeNull();
    }

    [Test]
    public async Task ABudgetWithNoLinesSaysWhyThereIsNothingToChoose()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, withBudget: false);
        await home.PostAsync<BudgetDto>("/api/budgets", new CreateBudgetRequest(home.Year));
        string url = await home.UploadAsync(home.Cheque()
            .Row("02 Mar", "Corner Shop", "250.00")
            .Row("03 Mar", "Bus Stop", "30.00")
            .Row("04 Mar", "Acme Pay", "9,000.00Cr"));

        IHtmlDocument page = await home.PageAsync(url);
        IHtmlDocument form = await (await home.Client.HtmxAsync(HttpMethod.Get, $"{url}/rows/1/form")).DocumentAsync();

        page.QuerySelectorAll("[data-testid='statement-budget-gap']").Select(gap => gap.TextContent.Trim()).ShouldBe(
        [
            $"Your {home.Year} budget has no expense lines yet, so 2 rows have nowhere to go. Add the lines you need, then come back. Open the {home.Year} budget",
            $"Your {home.Year} budget has no income lines yet, so 1 row has nowhere to go. Add the lines you need, then come back. Open the {home.Year} budget"
        ]);
        page.QuerySelector("[data-testid='statement-budget-link']")!.GetAttribute("href").ShouldBe($"/budgets?year={home.Year}");
        page.ByTestId("statement-guide").TextContent.ShouldContain("choose the line it belongs to");
        form.FindByTestId("statement-row-nowhere").ShouldNotBeNull();
    }

    [Test]
    public async Task ASaveOverSomeoneElsesIsRefused()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Bus Stop", "30.00"));
        await home.PutOnAsync(url, 2, home.Transport);
        IHtmlDocument mine = await home.PageAsync(url);
        await home.PutOnAsync(url, 1, home.Transport);

        HttpResponseMessage chosen = await home.ChooseAsync(url, 1, StatementHousehold.VersionOf(mine), ("what", "payment"), ("split-target", $"line:{home.Groceries}"));
        HttpResponseMessage confirmed = await home.ConfirmAsync(url, mine);

        foreach (HttpResponseMessage refused in (HttpResponseMessage[])[chosen, confirmed])
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            refused.Triggers().ShouldContain("has changed since you opened it");
            refused.Triggers().ShouldContain("statement-changed");
        }

        (await home.OutcomesAsync(url)).ShouldBe(["Travel · Transport", "Travel · Transport"]);
        (await home.PaymentsAsync(home.Transport)).ShouldBeEmpty();
    }

    [Test]
    public async Task ASavedChoiceAnswersWithTheRowAndTheBar()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Bus Stop", "30.00"));

        HttpResponseMessage saved = await home.ChooseAsync(url, 1, null, ("what", "payment"), ("split-target", $"line:{home.Groceries}"));
        IHtmlDocument fragment = await saved.DocumentAsync();
        HttpResponseMessage wrong = await home.ChooseAsync(url, 2, null, ("what", "payment"), ("split-target", $"line:{home.Salary}"));
        HttpResponseMessage nothing = await home.ChooseAsync(url, 2, null, ("what", "something else"));
        HttpResponseMessage noRow = await home.ChooseAsync(url, 9, null, ("what", "payment"));

        fragment.ByTestId("statement-row").Id.ShouldBe("statement-row-1");
        fragment.ByTestId("statement-row-outcome").TextContent.Trim().ShouldBe("Food · Groceries");
        fragment.ByTestId("statement-bar").GetAttribute("hx-swap-oob").ShouldBe("true");
        fragment.ByTestId("statement-confirm").TextContent.Trim().ShouldBe("Record 1 payment");
        wrong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await wrong.DocumentAsync()).FindByTestId("statement-row-problem").ShouldNotBeNull();
        nothing.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        noRow.Triggers().ShouldContain("statement-changed");
    }

    [Test]
    public async Task TheFormChangesARow()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string url = await home.UploadAsync(home.Cheque().Row("05 Mar", "Shop Credit", "90.00Cr"));
        string row = $"{url}/rows/1";

        IHtmlDocument opened = await (await home.Client.HtmxAsync(HttpMethod.Get, $"{row}/form")).DocumentAsync();
        IHtmlDocument refund = await RefreshAsync("kind", ("what", "payment"), ("kind", "Refund"), ("split-target", $"line:{home.Salary}"));
        IHtmlDocument split = await RefreshAsync("add-split", ("what", "payment"), ("kind", "Refund"), ("split-target", $"line:{home.Groceries}"));
        IHtmlDocument whole = await RefreshAsync("remove-split-1", ("what", "payment"), ("kind", "Refund"),
            ("split-target", $"line:{home.Groceries}"), ("split-amount", "1"), ("split-target", ""), ("split-amount", ""));
        IHtmlDocument leaveOut = await RefreshAsync("what", ("what", "not-a-payment"));
        HttpResponseMessage uneven = await home.ChooseAsync(url, 1, null, ("editing", "true"), ("what", "payment"), ("kind", "Refund"),
            ("split-target", $"line:{home.Groceries}"), ("split-amount", "10"), ("split-target", $"line:{home.Transport}"), ("split-amount", "20"));
        HttpResponseMessage blank = await home.ChooseAsync(url, 1, null, ("editing", "true"), ("what", "payment"), ("kind", "Refund"), ("note", new string('x', 501)),
            ("split-target", ""), ("split-amount", ""), ("split-target", ""), ("split-amount", ""));
        IHtmlDocument cancelled = await (await home.Client.HtmxAsync(HttpMethod.Get, row)).DocumentAsync();
        HttpResponseMessage later = await home.ChooseAsync(url, 1, null, ("editing", "true"), ("what", "payment"), ("note", "Look at this"), ("split-target", ""));

        ItShouldOpenFilledIn();
        ItShouldApplyEachChange();
        await ItShouldShowWhatIsWrong();
        cancelled.FindByTestId("statement-row").ShouldNotBeNull();
        (await later.DocumentAsync()).ByTestId("statement-row-note").TextContent.ShouldBe("Note: Look at this");

        async Task<IHtmlDocument> RefreshAsync(string changed, params (string Name, string Value)[] fields) => await (await home.Client.HtmxAsync(
            HttpMethod.Post, $"{row}/form", [new("changed", changed), .. fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value))])).DocumentAsync();

        void ItShouldOpenFilledIn()
        {
            ValueOf(opened, "statement-row-what").ShouldBe("payment");
            ValueOf(opened, "statement-row-kind").ShouldBe("IncomePayment");
            ((IHtmlInputElement)opened.ByTestId("statement-row-note-input")).Value.ShouldBe("Shop Credit");
        }

        void ItShouldApplyEachChange()
        {
            ValueOf(refund, "statement-row-split-target").ShouldBeEmpty("a refund doesn't go on an income line");
            split.QuerySelectorAll("[data-testid='statement-row-split-amount']").Length.ShouldBe(2);
            whole.QuerySelectorAll("[data-testid='statement-row-split']").Length.ShouldBe(1);
            ValueOf(whole, "statement-row-split-target").ShouldBe($"line:{home.Groceries}");
            leaveOut.FindByTestId("statement-row-split").ShouldBeNull();
        }

        async Task ItShouldShowWhatIsWrong()
        {
            uneven.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await uneven.DocumentAsync()).FindByTestId("statement-row-form-error").ShouldNotBeNull();
            blank.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await blank.DocumentAsync()).QuerySelectorAll("[data-testid^='error-']").Length.ShouldBe(5);
        }

        static string ValueOf(IHtmlDocument form, string select) => ((IHtmlSelectElement)form.ByTestId(select)).Value;
    }

    [Test]
    public async Task UnreadRowsAreMarkedAsSeenAndFinishTheStatement()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Smudged ####", null).Row("03 Mar", "Own Savings", "500.00"));
        IHtmlDocument attention = await home.PageAsync($"{url}?show=attention");
        await home.ChooseAsync(url, 2, null, ("what", "not-a-payment"));
        await home.ConfirmAsync(url);

        HttpResponseMessage seen = await home.Client.HtmxAsync(
            HttpMethod.Post, $"{url}/rows/1/seen", [new("version", StatementHousehold.VersionOf(await home.PageAsync(url)))]);
        IHtmlDocument finished = await home.PageAsync(url);
        HttpResponseMessage discard = await home.Client.HtmxAsync(HttpMethod.Post, $"{url}/discard");
        IHtmlDocument list = await home.PageAsync("/statements");

        attention.QuerySelectorAll("[data-testid='statement-row']").Length.ShouldBe(2);
        attention.QuerySelector("[aria-current='true']")!.TextContent.ShouldBe("Needs you");
        seen.Triggers().ShouldContain("statement-changed");
        finished.FindByTestId("statement-finished").ShouldNotBeNull();
        discard.Triggers().ShouldContain("Some rows of this statement are confirmed");
        list.ByTestId("statement-item-status").TextContent.ShouldBe("Finished");
    }

    [Test]
    public async Task TheNavigationAndTheRailCountStatementsUntilTheyAreFinished()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string budget = $"/budgets?year={home.Year}&panel=payments";
        string url = await home.UploadAsync(home.Cheque().Row("03 Mar", "Own Savings", "500.00"));

        IHtmlDocument waiting = await home.PageAsync(budget);
        IHtmlDocument list = await home.PageAsync(waiting.ByTestId("import-statement").GetAttribute("href")!);
        await home.ChooseAsync(url, 1, null, ("what", "not-a-payment"));
        await home.ConfirmAsync(url);
        IHtmlDocument done = await home.PageAsync(budget);

        waiting.ByTestId("budget-rail-count").TextContent.Trim().ShouldBe("1 statement waiting to be checked");
        waiting.ByTestId("rail-statement").GetAttribute("href").ShouldBe(url);
        waiting.ByTestId("rail-statement").TextContent.ShouldContain("1 row to decide");
        list.ByTestId("statement-item-status").TextContent.ShouldBe("1 row to decide");
        list.ByTestId("statements-close").GetAttribute("href").ShouldBe(budget);
        done.FindByTestId("receipt-count").ShouldBeNull();
        done.FindByTestId("rail-statement").ShouldBeNull();
    }

    [Test]
    public async Task ARowOfAStatementThatIsGoneGoesToTheList()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, withBudget: false);
        string url = $"/statements/{Guid.NewGuid()}";

        foreach (HttpResponseMessage response in (HttpResponseMessage[])
        [
            await home.Client.HtmxAsync(HttpMethod.Get, $"{url}/rows/1"),
            await home.Client.HtmxAsync(HttpMethod.Get, $"{url}/rows/1/form"),
            await home.Client.HtmxAsync(HttpMethod.Post, $"{url}/rows/1/form", []),
            await home.Client.HtmxAsync(HttpMethod.Post, $"{url}/rows/1", []),
            await home.Client.HtmxAsync(HttpMethod.Post, $"{url}/rows/1/seen", []),
            await home.Client.HtmxAsync(HttpMethod.Post, $"{url}/confirm", [])
        ])
        {
            response.Headers.GetValues("HX-Location").Single().ShouldContain("/statements");
        }
    }
}
