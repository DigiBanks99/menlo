using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Application.Common;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The payment endpoints under <c>/api/budgets/{year}</c>: recording a payment, Nothing this month, reading a month of
/// payments on a line or a category, and the form's defaults, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class PaymentEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AMemberRecordsAPaymentSplitAcrossTwoLines()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);

        HttpResponseMessage response = await RecordAsync(
            client, year, Request(setup, 3, 350m, "Pick n Pay", (setup.Water.Id, null, 300m), (setup.Rates.Id, null, 50m)));
        PaymentDto? payment = await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);
        int stored = await StoredCountAsync(factory, year);

        ItShouldBeCreated();
        ItShouldPointToThePayment();
        ItShouldAnswerWithThePaymentAndItsSplits();
        ItShouldStoreIt();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPointToThePayment() => response.Headers.Location
            .ShouldBe(new Uri($"/api/budgets/{year}/payments/{payment!.Id}", UriKind.Relative));

        void ItShouldAnswerWithThePaymentAndItsSplits() => payment.ShouldNotBeNull().ShouldSatisfyAllConditions(
            p => p.Kind.ShouldBe(PaymentKind.ExpensePayment),
            p => p.Amount.ShouldBe(350m),
            p => p.MemberId.ShouldBe(setup.Member.Id.Value),
            p => p.Note.ShouldBe("Pick n Pay"),
            p => p.IsNothingThisMonth.ShouldBeFalse(),
            p => p.Splits.Select(s => (s.LineId, s.Amount)).ShouldBe([(setup.Water.Id, 300m), (setup.Rates.Id, 50m)], ignoreOrder: true));

        void ItShouldStoreIt() => stored.ShouldBe(1);
    }

    [Test]
    public async Task AMemberRecordsAnUnsortedSplitOnACategory()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);

        HttpResponseMessage response = await RecordAsync(
            client, year, Request(setup, 6, 200m, null, (null, setup.Home.Id, 200m)));
        PaymentDto? payment = await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);

        ItShouldBeCreated();
        ItShouldBeUnsortedOnTheCategory();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldBeUnsortedOnTheCategory() => payment.ShouldNotBeNull().Splits
            .Single().ShouldSatisfyAllConditions(
                s => s.LineId.ShouldBeNull(),
                s => s.CategoryId.ShouldBe(setup.Home.Id));
    }

    [Test]
    public async Task ThePaymentIsForTheSignedInMemberWhenNoMemberIsGiven()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        RecordPaymentRequest request = Request(setup, 2, 10m, null, (setup.Water.Id, null, 10m)) with { MemberId = null };

        HttpResponseMessage response = await RecordAsync(client, year, request);
        PaymentDto? payment = await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);
        Guid signedIn = await SignedInMemberAsync(client);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        payment.ShouldNotBeNull().MemberId.ShouldBe(signedIn);
    }

    [Test]
    public async Task APaymentThatBreaksARuleIsRefusedAndNotStored()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        PayslipDto payslip = await AddPayslipAsync(client, year, setup.Member);

        HttpResponseMessage doNotAddUp = await RecordAsync(client, year, Request(setup, 3, 100m, null, (setup.Water.Id, null, 60m)));
        HttpResponseMessage noSplits = await RecordAsync(client, year, Request(setup, 3, 100m, null));
        HttpResponseMessage zero = await RecordAsync(client, year, Request(setup, 3, 0m, null, (setup.Water.Id, null, 0m)));
        HttpResponseMessage wrongYear = await RecordAsync(
            client, year, Request(setup, 3, 10m, null, (setup.Water.Id, null, 10m)) with { Date = new DateOnly(year + 1, 3, 1) });
        HttpResponseMessage incomeOnExpenseLine = await RecordAsync(
            client, year, Request(setup, 3, 10m, null, (setup.Water.Id, null, 10m)) with { Kind = PaymentKind.IncomePayment });
        HttpResponseMessage takesNoPayments = await RecordAsync(client, year, Request(setup, 3, 10m, null, (payslip.NetPay.Id, null, 10m)));
        HttpResponseMessage noSuchLine = await RecordAsync(client, year, Request(setup, 3, 10m, null, (Guid.NewGuid(), null, 10m)));
        HttpResponseMessage both = await RecordAsync(client, year, Request(setup, 3, 10m, null, (setup.Water.Id, setup.Home.Id, 10m)));
        HttpResponseMessage notAMember = await RecordAsync(
            client, year, Request(setup, 3, 10m, null, (setup.Water.Id, null, 10m)) with { MemberId = Guid.NewGuid() });
        HttpResponseMessage noKind = await RecordAsync(
            client, year, Request(setup, 3, 10m, null, (setup.Water.Id, null, 10m)) with { Kind = null });

        ItShouldRefuseEach();
        ItShouldNotStoreAny();

        void ItShouldRefuseEach() => new[]
        {
            doNotAddUp, noSplits, zero, wrongYear, incomeOnExpenseLine, takesNoPayments, noSuchLine, both, notAMember, noKind
        }.ShouldAllBe(response => response.StatusCode == HttpStatusCode.BadRequest);

        void ItShouldNotStoreAny() => StoredCountAsync(factory, year).GetAwaiter().GetResult().ShouldBe(0);
    }

    [Test]
    public async Task AYearWithNoBudgetHasNoPayments()
    {
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        int year = TestYears.Next();
        Guid anything = Guid.NewGuid();

        HttpResponseMessage record = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payments",
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(year, 1, 1), 1m, null, null, [new PaymentSplitRequest(anything, null, 1m)]),
            Cancellation);
        HttpResponseMessage nothing = await client.PostAsync($"/api/budgets/{year}/lines/{anything}/months/1/nothing-this-month", null, Cancellation);
        HttpResponseMessage forLine = await client.GetAsync($"/api/budgets/{year}/lines/{anything}/months/1/payments", Cancellation);
        HttpResponseMessage forCategory = await client.GetAsync($"/api/budgets/{year}/categories/{anything}/months/1/payments", Cancellation);
        HttpResponseMessage defaults = await client.GetAsync($"/api/budgets/{year}/payments/defaults", Cancellation);

        new[] { record, nothing, forLine, forCategory, defaults }.ShouldAllBe(response => response.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task NothingThisMonthIsRecordedOnceForALineWithNothingElseInTheMonth()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        await RecordAsync(client, year, Request(setup, 4, 25m, null, (setup.Rates.Id, null, 25m)));

        HttpResponseMessage first = await NothingAsync(client, year, setup.Water.Id, 3);
        PaymentDto? nothing = await first.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);
        HttpResponseMessage again = await NothingAsync(client, year, setup.Water.Id, 3);
        HttpResponseMessage afterAPayment = await NothingAsync(client, year, setup.Rates.Id, 4);
        HttpResponseMessage otherMonth = await NothingAsync(client, year, setup.Water.Id, 5);
        HttpResponseMessage badMonth = await NothingAsync(client, year, setup.Water.Id, 13);
        HttpResponseMessage noSuchLine = await NothingAsync(client, year, Guid.NewGuid(), 3);
        Guid signedIn = await SignedInMemberAsync(client);

        ItShouldBeCreatedAsAnR0PaymentOnTheFirst();
        ItShouldRefuseItTwice();
        ItShouldRefuseItAfterAPaymentInTheMonth();
        ItShouldAllowItInAnotherMonth();
        ItShouldRefuseAMonthThatIsNotOne();
        ItShouldNotFindALineThatIsNotInTheBudget();

        void ItShouldBeCreatedAsAnR0PaymentOnTheFirst()
        {
            first.StatusCode.ShouldBe(HttpStatusCode.Created);
            nothing.ShouldNotBeNull().ShouldSatisfyAllConditions(
                p => p.IsNothingThisMonth.ShouldBeTrue(),
                p => p.Amount.ShouldBe(0m),
                p => p.Date.ShouldBe(new DateOnly(year, 3, 1)),
                p => p.Kind.ShouldBe(PaymentKind.ExpensePayment),
                p => p.MemberId.ShouldBe(signedIn),
                p => p.Splits.Single().LineId.ShouldBe(setup.Water.Id));
        }

        void ItShouldRefuseItTwice() => again.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        void ItShouldRefuseItAfterAPaymentInTheMonth() => afterAPayment.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        void ItShouldAllowItInAnotherMonth() => otherMonth.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldRefuseAMonthThatIsNotOne() => badMonth.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        void ItShouldNotFindALineThatIsNotInTheBudget() => noSuchLine.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task AMonthOfPaymentsOnALineHoldsThatLinesSplitsOldestFirst()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        await RecordAsync(client, year, Request(setup, 3, 90m, "Late", (setup.Water.Id, null, 90m)) with { Date = new DateOnly(year, 3, 20) });
        await RecordAsync(client, year, Request(setup, 3, 100m, "Both", (setup.Water.Id, null, 60m), (setup.Rates.Id, null, 40m)) with { Date = new DateOnly(year, 3, 2) });
        await RecordAsync(client, year, Request(setup, 4, 5m, "April", (setup.Water.Id, null, 5m)));
        await RecordAsync(client, year, Request(setup, 3, 7m, "Sorted later", (null, setup.Home.Id, 7m)));

        IReadOnlyList<MonthPaymentDto> water = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Water.Id}/months/3/payments");
        IReadOnlyList<MonthPaymentDto> rates = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Rates.Id}/months/3/payments");
        HttpResponseMessage noSuchLine = await client.GetAsync($"/api/budgets/{year}/lines/{Guid.NewGuid()}/months/3/payments", Cancellation);
        HttpResponseMessage badMonth = await client.GetAsync($"/api/budgets/{year}/lines/{setup.Water.Id}/months/0/payments", Cancellation);

        ItShouldListTheLinesPaymentsOldestFirst();
        ItShouldShowTheSplitsShareAndThePaymentsAmount();
        ItShouldNotListOtherMonthsOrUnsortedSplits();
        ItShouldKeepEachLinesSplitsApart();
        ItShouldNotFindALineThatIsNotInTheBudget();
        ItShouldRefuseAMonthThatIsNotOne();

        void ItShouldListTheLinesPaymentsOldestFirst() => water.Select(p => p.Note).ShouldBe(["Both", "Late"]);

        void ItShouldShowTheSplitsShareAndThePaymentsAmount() => water[0].ShouldSatisfyAllConditions(
            p => p.SplitAmount.ShouldBe(60m),
            p => p.PaymentAmount.ShouldBe(100m),
            p => p.IsUnsorted.ShouldBeFalse(),
            p => p.IsNothingThisMonth.ShouldBeFalse(),
            p => p.MemberId.ShouldBe(setup.Member.Id.Value));

        void ItShouldNotListOtherMonthsOrUnsortedSplits() => water.ShouldNotContain(p => p.Note == "April" || p.Note == "Sorted later");

        void ItShouldKeepEachLinesSplitsApart() => rates.Select(p => p.SplitAmount).ShouldBe([40m]);

        void ItShouldNotFindALineThatIsNotInTheBudget() => noSuchLine.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldRefuseAMonthThatIsNotOne() => badMonth.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task AMonthOfPaymentsOnACategoryHoldsItsLinesSplitsAndItsUnsortedSplits()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        await RecordAsync(client, year, Request(setup, 3, 100m, "Both", (setup.Water.Id, null, 60m), (null, setup.Home.Id, 40m)) with { Date = new DateOnly(year, 3, 2) });
        await RecordAsync(client, year, Request(setup, 3, 10m, "Rates", (setup.Rates.Id, null, 10m)) with { Date = new DateOnly(year, 3, 9) });
        await RecordAsync(client, year, Request(setup, 5, 1m, "May", (setup.Rates.Id, null, 1m)));
        await NothingAsync(client, year, setup.Water.Id, 8);

        IReadOnlyList<MonthPaymentDto> march = await ReadAsync(client, $"/api/budgets/{year}/categories/{setup.Home.Id}/months/3/payments");
        IReadOnlyList<MonthPaymentDto> august = await ReadAsync(client, $"/api/budgets/{year}/categories/{setup.Home.Id}/months/8/payments");
        HttpResponseMessage noSuchCategory = await client.GetAsync($"/api/budgets/{year}/categories/{Guid.NewGuid()}/months/3/payments", Cancellation);

        ItShouldListTheLinesSplitsAndTheUnsortedSplitsMarked();
        ItShouldMarkNothingThisMonth();
        ItShouldNotFindACategoryThatIsNotInTheBudget();

        void ItShouldListTheLinesSplitsAndTheUnsortedSplitsMarked() => march
            .Select(p => (p.Note, p.SplitAmount, p.IsUnsorted))
            .ShouldBe([("Both", 60m, false), ("Both", 40m, true), ("Rates", 10m, false)], ignoreOrder: true);

        void ItShouldMarkNothingThisMonth() => august.ShouldHaveSingleItem().IsNothingThisMonth.ShouldBeTrue();

        void ItShouldNotFindACategoryThatIsNotInTheBudget() => noSuchCategory.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task TheMemberToFillInIsTheOneEveryLinePointsTo()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        User other = await NewMemberAsync(factory);
        LineDto sharedLine = await AddLineAsync(client, year, setup.Home, "Shared", LineDirection.Expense, [new PayerDto(setup.Member.Id.Value, 50), new PayerDto(other.Id.Value, 50)], new BeneficiaryDto(Household: true));
        LineDto othersLine = await AddLineAsync(client, year, setup.Home, "Others", LineDirection.Expense, [new PayerDto(other.Id.Value, 100)], new BeneficiaryDto(Household: true));
        LineDto salary = await AddLineAsync(client, year, setup.Home, "Salary", LineDirection.Income, [new PayerDto(setup.Member.Id.Value, 100)], new BeneficiaryDto(Household: false, MemberId: other.Id.Value));
        Guid signedIn = await SignedInMemberAsync(client);

        PaymentDefaultsDto one = await DefaultsAsync(client, year, $"lines={setup.Water.Id}");
        PaymentDefaultsDto same = await DefaultsAsync(client, year, $"lines={setup.Water.Id}&lines={setup.Rates.Id}");
        PaymentDefaultsDto different = await DefaultsAsync(client, year, $"lines={setup.Water.Id}&lines={othersLine.Id}");
        PaymentDefaultsDto shared = await DefaultsAsync(client, year, $"lines={sharedLine.Id}");
        PaymentDefaultsDto unsorted = await DefaultsAsync(client, year, $"lines={setup.Water.Id}&categories={setup.Home.Id}");
        PaymentDefaultsDto income = await DefaultsAsync(client, year, $"kind=IncomePayment&lines={salary.Id}");
        PaymentDefaultsDto none = await DefaultsAsync(client, year, "");

        ItShouldBeTheOnePayerOfASingleLine();
        ItShouldBeTheSameMemberWhenEveryLineAgrees();
        ItShouldBeTheSignedInMemberWhenLinesDisagree();
        ItShouldBeTheSignedInMemberForASharedLine();
        ItShouldBeTheSignedInMemberForAnUnsortedSplit();
        ItShouldBeAnIncomeLinesMemberBeneficiary();
        ItShouldBeTheSignedInMemberWithNothingPicked();

        void ItShouldBeTheOnePayerOfASingleLine() => one.MemberId.ShouldBe(setup.Member.Id.Value);

        void ItShouldBeTheSameMemberWhenEveryLineAgrees() => same.MemberId.ShouldBe(setup.Member.Id.Value);

        void ItShouldBeTheSignedInMemberWhenLinesDisagree() => different.MemberId.ShouldBe(signedIn);

        void ItShouldBeTheSignedInMemberForASharedLine() => shared.MemberId.ShouldBe(signedIn);

        void ItShouldBeTheSignedInMemberForAnUnsortedSplit() => unsorted.MemberId.ShouldBe(signedIn);

        void ItShouldBeAnIncomeLinesMemberBeneficiary() => income.MemberId.ShouldBe(other.Id.Value);

        void ItShouldBeTheSignedInMemberWithNothingPicked() => none.MemberId.ShouldBe(signedIn);
    }

    [Test]
    public async Task TheLineMatchedFromTheNoteIsTheLargestSplitOfTheLatestPaymentWithThatNote()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        await RecordAsync(client, year, Request(setup, 1, 10m, "Checkers", (setup.Water.Id, null, 10m)) with { Date = new DateOnly(year, 1, 5) });
        await RecordAsync(client, year, Request(setup, 2, 100m, " checkers ", (setup.Water.Id, null, 30m), (setup.Rates.Id, null, 70m)) with { Date = new DateOnly(year, 2, 5) });
        await RecordAsync(client, year, Request(setup, 3, 500m, "Checkers", (setup.Water.Id, null, 500m)) with { Kind = PaymentKind.Refund, Date = new DateOnly(year, 3, 5) });

        PaymentDefaultsDto latest = await DefaultsAsync(client, year, "kind=ExpensePayment&note=CHECKERS");
        PaymentDefaultsDto refund = await DefaultsAsync(client, year, "kind=Refund&note=Checkers");
        PaymentDefaultsDto otherNote = await DefaultsAsync(client, year, "kind=ExpensePayment&note=Woolworths");
        PaymentDefaultsDto noNote = await DefaultsAsync(client, year, "kind=ExpensePayment");
        PaymentDefaultsDto otherKind = await DefaultsAsync(client, year, "kind=IncomePayment&note=Checkers");

        ItShouldTakeTheLargestSplitOfTheLatestPaymentOfThatKind();
        ItShouldKeepKindsApart();
        ItShouldMatchNothingForAnotherNoteOrNoNote();

        void ItShouldTakeTheLargestSplitOfTheLatestPaymentOfThatKind() => latest.ShouldSatisfyAllConditions(
            d => d.MatchedLineId.ShouldBe(setup.Rates.Id),
            d => d.MatchedNote.ShouldBe("checkers"));

        void ItShouldKeepKindsApart() => (refund.MatchedLineId, otherKind.MatchedLineId).ShouldBe((setup.Water.Id, null));

        void ItShouldMatchNothingForAnotherNoteOrNoNote() => (otherNote.MatchedLineId, noNote.MatchedLineId).ShouldBe((null, null));
    }

    [Test]
    public async Task AMemberChangesEveryFieldOfAPayment()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        User other = await NewMemberAsync(factory);
        PaymentDto original = await RecordedAsync(client, year, Request(setup, 3, 350m, "Pick n Pay", (setup.Water.Id, null, 300m), (setup.Rates.Id, null, 50m)));

        HttpResponseMessage response = await ChangeAsync(
            client, year, original.Id, ChangeOf(setup, 5, 90m, "Checkers", (setup.Rates.Id, null, 1m)) with { MemberId = other.Id.Value, Kind = PaymentKind.Refund });
        PaymentDto? changed = await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);
        IReadOnlyList<MonthPaymentDto> inMarch = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Water.Id}/months/3/payments");
        IReadOnlyList<MonthPaymentDto> inMay = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Rates.Id}/months/5/payments");

        ItShouldBeOk();
        ItShouldAnswerWithTheChangedPayment();
        ItShouldLeaveTheOldMonthAndShowTheNewOne();

        void ItShouldBeOk() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldAnswerWithTheChangedPayment() => changed.ShouldNotBeNull().ShouldSatisfyAllConditions(
            p => p.Id.ShouldBe(original.Id),
            p => p.Kind.ShouldBe(PaymentKind.Refund),
            p => p.Date.ShouldBe(new DateOnly(year, 5, 14)),
            p => p.Amount.ShouldBe(90m),
            p => p.MemberId.ShouldBe(other.Id.Value),
            p => p.Note.ShouldBe("Checkers"),
            p => p.Splits.Select(split => (split.LineId, split.Amount)).ShouldBe([(setup.Rates.Id, 90m)]));

        void ItShouldLeaveTheOldMonthAndShowTheNewOne() => (inMarch.Count, inMay.Single().SplitAmount).ShouldBe((0, 90m));
    }

    [Test]
    public async Task ChangingTheDateIntoAnotherYearMovesThePaymentToThatYearsBudget()
    {
        int year = TestYears.Next();
        int nextYear = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        Setup next = await SetUpAsync(factory, client, nextYear);
        int noBudgetYear = TestYears.Next();
        PaymentDto original = await RecordedAsync(client, year, Request(setup, 3, 100m, null, (setup.Water.Id, null, 100m)));

        HttpResponseMessage oldLines = await ChangeAsync(
            client, year, original.Id, ChangeOf(next, 3, 100m, null, (setup.Water.Id, null, 100m)));
        HttpResponseMessage noBudget = await ChangeAsync(
            client, year, original.Id, ChangeOf(setup, 3, 100m, null, (setup.Water.Id, null, 100m)) with { Date = new DateOnly(noBudgetYear, 3, 1) });
        HttpResponseMessage moved = await ChangeAsync(
            client, year, original.Id, ChangeOf(next, 3, 100m, null, (next.Water.Id, null, 100m)));
        HttpResponseMessage inOldYear = await client.PutAsJsonAsync(
            $"/api/budgets/{year}/payments/{original.Id}", ChangeOf(setup, 3, 100m, null, (setup.Water.Id, null, 100m)), Cancellation);
        IReadOnlyList<MonthPaymentDto> inNewYear = await ReadAsync(client, $"/api/budgets/{nextYear}/lines/{next.Water.Id}/months/3/payments");

        ItShouldRefuseSplitsOnTheOldYearsLines();
        ItShouldRefuseAYearWithNoBudget();
        ItShouldMoveIt();

        void ItShouldRefuseSplitsOnTheOldYearsLines() => oldLines.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        void ItShouldRefuseAYearWithNoBudget() => noBudget.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        void ItShouldMoveIt() => (moved.StatusCode, inOldYear.StatusCode, inNewYear.Single().PaymentId)
            .ShouldBe((HttpStatusCode.OK, HttpStatusCode.NotFound, original.Id));
    }

    [Test]
    public async Task APaymentThatBreaksARuleIsNotChanged()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        PaymentDto original = await RecordedAsync(
            client, year, Request(setup, 3, 100m, "Pick n Pay", (setup.Water.Id, null, 60m), (setup.Rates.Id, null, 40m)));

        HttpResponseMessage doNotAddUp = await ChangeAsync(
            client, year, original.Id, ChangeOf(setup, 3, 100m, null, (setup.Water.Id, null, 60m), (setup.Rates.Id, null, 10m)));
        HttpResponseMessage incomeOnExpenseLine = await ChangeAsync(
            client, year, original.Id, ChangeOf(setup, 3, 100m, null, (setup.Water.Id, null, 100m)) with { Kind = PaymentKind.IncomePayment });
        HttpResponseMessage zero = await ChangeAsync(client, year, original.Id, ChangeOf(setup, 3, 0m, null, (setup.Water.Id, null, 1m)));
        HttpResponseMessage notAMember = await ChangeAsync(
            client, year, original.Id, ChangeOf(setup, 3, 100m, null, (setup.Water.Id, null, 100m)) with { MemberId = Guid.NewGuid() });
        IReadOnlyList<MonthPaymentDto> stored = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Water.Id}/months/3/payments");

        ItShouldRefuseEach();
        ItShouldKeepThePayment();

        void ItShouldRefuseEach() => new[] { doNotAddUp, incomeOnExpenseLine, zero, notAMember }
            .ShouldAllBe(response => response.StatusCode == HttpStatusCode.BadRequest);

        void ItShouldKeepThePayment() => stored.Single().ShouldSatisfyAllConditions(
            p => p.PaymentAmount.ShouldBe(100m),
            p => p.SplitAmount.ShouldBe(60m),
            p => p.Note.ShouldBe("Pick n Pay"));
    }

    [Test]
    public async Task NothingThisMonthCanBeRemovedButNotChanged()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        HttpResponseMessage recorded = await NothingAsync(client, year, setup.Water.Id, 4);
        PaymentDto nothing = (await recorded.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation)).ShouldNotBeNull();

        HttpResponseMessage change = await ChangeAsync(client, year, nothing.Id, ChangeOf(setup, 4, 10m, null, (setup.Water.Id, null, 10m)));
        HttpResponseMessage remove = await client.DeleteAsync($"/api/budgets/{year}/payments/{nothing.Id}", Cancellation);

        (change.StatusCode, remove.StatusCode).ShouldBe((HttpStatusCode.BadRequest, HttpStatusCode.NoContent));
        (await StoredCountAsync(factory, year)).ShouldBe(0);
    }

    [Test]
    public async Task AMemberRemovesAPaymentForGood()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        PaymentDto first = await RecordedAsync(client, year, Request(setup, 3, 100m, null, (setup.Water.Id, null, 60m), (setup.Rates.Id, null, 40m)));
        PaymentDto second = await RecordedAsync(client, year, Request(setup, 3, 25m, null, (setup.Water.Id, null, 25m)));

        HttpResponseMessage removed = await client.DeleteAsync($"/api/budgets/{year}/payments/{first.Id}", Cancellation);
        HttpResponseMessage again = await client.DeleteAsync($"/api/budgets/{year}/payments/{first.Id}", Cancellation);
        IReadOnlyList<MonthPaymentDto> left = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Water.Id}/months/3/payments");
        int splitsStored = await StoredSplitCountAsync(factory, first.Id);

        ItShouldBeRemoved();
        ItShouldNotFindItAgain();
        ItShouldLeaveTheOthersAndDropTheSplits();

        void ItShouldBeRemoved() => removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldNotFindItAgain() => again.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldLeaveTheOthersAndDropTheSplits() => (left.Single().PaymentId, splitsStored).ShouldBe((second.Id, 0));
    }

    [Test]
    public async Task APaymentOfAnotherYearIsNotFoundThroughThisYear()
    {
        int year = TestYears.Next();
        int other = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        Setup otherSetup = await SetUpAsync(factory, client, other);
        PaymentDto payment = await RecordedAsync(client, year, Request(setup, 3, 100m, null, (setup.Water.Id, null, 100m)));

        HttpResponseMessage change = await ChangeAsync(client, other, payment.Id, ChangeOf(otherSetup, 3, 100m, null, (otherSetup.Water.Id, null, 100m)));
        HttpResponseMessage remove = await client.DeleteAsync($"/api/budgets/{other}/payments/{payment.Id}", Cancellation);
        HttpResponseMessage sort = await SortAsync(client, other, payment.Id, Guid.NewGuid(), otherSetup.Water.Id);
        HttpResponseMessage noBudget = await client.DeleteAsync($"/api/budgets/{TestYears.Next()}/payments/{payment.Id}", Cancellation);

        new[] { change, remove, sort, noBudget }.ShouldAllBe(response => response.StatusCode == HttpStatusCode.NotFound);
    }

    [Test]
    public async Task APossibleDuplicateIsWarnedOnAddingUnlessSaveAnywayIsSet()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        PaymentDto first = await RecordedAsync(client, year, Request(setup, 3, 1000m, "Pick n Pay", (setup.Water.Id, null, 1000m)));

        Guid signedIn = await SignedInMemberAsync(client);
        Guid recordedBy = await CreatedByAsync(factory, first.Id);
        HttpResponseMessage warned = await RecordAsync(client, year, Request(setup, 3, 1000m, "Checkers", (setup.Rates.Id, null, 1000m)));
        using JsonDocument problem = JsonDocument.Parse(await warned.Content.ReadAsStringAsync(Cancellation));
        int afterWarning = await StoredCountAsync(factory, year);
        HttpResponseMessage otherAmount = await RecordAsync(client, year, Request(setup, 3, 999m, null, (setup.Rates.Id, null, 999m)));
        HttpResponseMessage otherDate = await RecordAsync(
            client, year, Request(setup, 3, 1000m, null, (setup.Rates.Id, null, 1000m)) with { Date = new DateOnly(year, 3, 15) });
        HttpResponseMessage otherKind = await RecordAsync(
            client, year, Request(setup, 3, 1000m, null, (setup.Rates.Id, null, 1000m)) with { Kind = PaymentKind.Refund });
        HttpResponseMessage anyway = await RecordAsync(
            client, year, Request(setup, 3, 1000m, "Checkers", (setup.Rates.Id, null, 1000m)) with { SaveAnyway = true });

        ItShouldWarnWithTheMatchingPayment();
        ItShouldStoreNothingOnTheWarning();
        ItShouldOnlyWarnForTheSameKindAmountAndDate();
        ItShouldSaveAnyway();

        void ItShouldWarnWithTheMatchingPayment()
        {
            warned.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            JsonElement match = problem.RootElement.GetProperty("match");
            match.GetProperty("paymentId").GetGuid().ShouldBe(first.Id);
            match.GetProperty("recordedBy").GetGuid().ShouldBe(recordedBy);
            match.GetProperty("lineId").GetGuid().ShouldBe(setup.Water.Id);
            match.GetProperty("amount").GetDecimal().ShouldBe(1000m);
        }

        void ItShouldStoreNothingOnTheWarning() => afterWarning.ShouldBe(1);

        void ItShouldOnlyWarnForTheSameKindAmountAndDate() => new[] { otherAmount, otherDate, otherKind }
            .ShouldAllBe(response => response.StatusCode == HttpStatusCode.Created);

        void ItShouldSaveAnyway() => anyway.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Test]
    public async Task APossibleDuplicateIsWarnedOnChangingTheDateOrAmountUnlessSaveAnywayIsSet()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        PaymentDto existing = await RecordedAsync(client, year, Request(setup, 3, 1000m, null, (setup.Water.Id, null, 1000m)));
        PaymentDto moving = await RecordedAsync(client, year, Request(setup, 4, 400m, "Checkers", (setup.Rates.Id, null, 400m)));

        HttpResponseMessage sameAsItself = await ChangeAsync(
            client, year, existing.Id, ChangeOf(setup, 3, 1000m, "Renamed", (setup.Water.Id, null, 1000m)));
        HttpResponseMessage newAmount = await ChangeAsync(client, year, moving.Id, ChangeOf(setup, 3, 1000m, "Checkers", (setup.Rates.Id, null, 1000m)));
        using JsonDocument problem = JsonDocument.Parse(await newAmount.Content.ReadAsStringAsync(Cancellation));
        IReadOnlyList<MonthPaymentDto> unchanged = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Rates.Id}/months/4/payments");
        HttpResponseMessage anyway = await ChangeAsync(
            client, year, moving.Id, ChangeOf(setup, 3, 1000m, "Checkers", (setup.Rates.Id, null, 1000m)) with { SaveAnyway = true });

        ItShouldNotWarnAboutItself();
        ItShouldWarnWithTheMatchingPayment();
        ItShouldStoreNothingOnTheWarning();
        ItShouldSaveAnyway();

        void ItShouldNotWarnAboutItself() => sameAsItself.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldWarnWithTheMatchingPayment()
        {
            newAmount.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            problem.RootElement.GetProperty("match").GetProperty("paymentId").GetGuid().ShouldBe(existing.Id);
        }

        void ItShouldStoreNothingOnTheWarning() => unchanged.Single().PaymentAmount.ShouldBe(400m);

        void ItShouldSaveAnyway() => anyway.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task AnUnsortedSplitIsSortedOntoALineInItsCategory()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        HttpResponseMessage otherCategory = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Transport"), Cancellation);
        CategoryDto transport = (await otherCategory.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        LineDto fuel = await AddLineAsync(
            client, year, transport, "Fuel", LineDirection.Expense, [new PayerDto(setup.Member.Id.Value, 100)], new BeneficiaryDto(Household: true));
        PaymentDto payment = await RecordedAsync(client, year, Request(setup, 6, 200m, null, (null, setup.Home.Id, 200m)));
        Guid splitId = payment.Splits.Single().Id;

        HttpResponseMessage outsideCategory = await SortAsync(client, year, payment.Id, splitId, fuel.Id);
        HttpResponseMessage unknownSplit = await SortAsync(client, year, payment.Id, Guid.NewGuid(), setup.Water.Id);
        HttpResponseMessage sorted = await SortAsync(client, year, payment.Id, splitId, setup.Water.Id);
        PaymentDto? answer = await sorted.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);
        HttpResponseMessage again = await SortAsync(client, year, payment.Id, splitId, setup.Rates.Id);
        IReadOnlyList<MonthPaymentDto> onLine = await ReadAsync(client, $"/api/budgets/{year}/lines/{setup.Water.Id}/months/6/payments");

        ItShouldRefuseALineOutsideTheCategory();
        ItShouldNotFindAnUnknownSplit();
        ItShouldMoveTheSplitToTheLine();
        ItShouldRefuseSortingItAgain();

        void ItShouldRefuseALineOutsideTheCategory() => outsideCategory.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        void ItShouldNotFindAnUnknownSplit() => unknownSplit.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        void ItShouldMoveTheSplitToTheLine()
        {
            sorted.StatusCode.ShouldBe(HttpStatusCode.OK);
            answer.ShouldNotBeNull().Splits.Single().ShouldSatisfyAllConditions(
                s => s.Id.ShouldBe(splitId),
                s => s.LineId.ShouldBe(setup.Water.Id),
                s => s.CategoryId.ShouldBeNull());
            onLine.Single().ShouldSatisfyAllConditions(m => m.IsUnsorted.ShouldBeFalse(), m => m.SplitAmount.ShouldBe(200m));
        }

        void ItShouldRefuseSortingItAgain() => again.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task ThePaymentEndpointsAreSwitchedOff()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory on = fixture.CreateFactory(BudgetOn);
        using HttpClient onClient = await on.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(on, onClient, year);
        await using PostgresTestWebApplicationFactory off = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "false" });
        using HttpClient offClient = await off.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage record = await RecordAsync(offClient, year, Request(setup, 3, 10m, null, (setup.Water.Id, null, 10m)));
        HttpResponseMessage nothing = await NothingAsync(offClient, year, setup.Water.Id, 3);
        HttpResponseMessage read = await offClient.GetAsync($"/api/budgets/{year}/lines/{setup.Water.Id}/months/3/payments", Cancellation);
        HttpResponseMessage defaults = await offClient.GetAsync($"/api/budgets/{year}/payments/defaults", Cancellation);

        new[] { record, nothing, read, defaults }.ShouldAllBe(response => response.StatusCode == HttpStatusCode.NotFound);
        (await StoredCountAsync(on, year)).ShouldBe(0);
    }

    [Test]
    public async Task ALineWithAPaymentIsNotRemoved()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        await RecordAsync(client, year, Request(setup, 3, 100m, null, (setup.Water.Id, null, 100m)));
        (await NothingAsync(client, year, setup.Water.Id, 5)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/lines/{setup.Water.Id}", Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        int stored = await StoredCountAsync(factory, year);

        ItShouldBeRefusedAsInUse();
        ItShouldKeepEveryPayment();

        void ItShouldBeRefusedAsInUse() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.LineInUse"));

        void ItShouldKeepEveryPayment() => stored.ShouldBe(2);
    }

    [Test]
    public async Task ALineWithOnlyNothingThisMonthIsRemovedWithThosePayments()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        (await NothingAsync(client, year, setup.Water.Id, 3)).EnsureSuccessStatusCode();
        (await NothingAsync(client, year, setup.Water.Id, 4)).EnsureSuccessStatusCode();
        await RecordAsync(client, year, Request(setup, 3, 50m, null, (setup.Rates.Id, null, 50m)));

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/lines/{setup.Water.Id}", Cancellation);
        int stored = await StoredCountAsync(factory, year);

        ItShouldRemoveTheLine();
        ItShouldRemoveItsNothingThisMonthPaymentsAndNoOthers();

        void ItShouldRemoveTheLine() => response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        void ItShouldRemoveItsNothingThisMonthPaymentsAndNoOthers() => stored.ShouldBe(1);
    }

    [Test]
    public async Task ACategoryWithUnsortedSplitsIsNotRemoved()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = await SetUpAsync(factory, client, year);
        CategoryDto school = (await (await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("School"), Cancellation))
            .Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        await RecordedAsync(client, year, Request(setup, 3, 80m, null, (null, school.Id, 80m)));

        HttpResponseMessage response = await client.DeleteAsync($"/api/budgets/{year}/categories/{school.Id}", Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        int stored = await StoredCountAsync(factory, year);

        ItShouldBeRefusedForItsUnsortedSplits();
        ItShouldKeepThePayment();

        void ItShouldBeRefusedForItsUnsortedSplits() => response.ShouldSatisfyAllConditions(
            r => r.StatusCode.ShouldBe(HttpStatusCode.Conflict),
            _ => problem.RootElement.GetProperty("code").GetString().ShouldBe("Budget.CategoryHasUnsortedSplits"));

        void ItShouldKeepThePayment() => stored.ShouldBe(1);
    }

    [Test]
    public async Task SomeoneWhoIsNotSignedInRecordsAPayment()
    {
        await using TestWebApplicationFactory factory = new() { SimulateUnauthenticated = true, ConfigurationOverrides = BudgetOn };
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/budgets/2030/payments",
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(2030, 1, 1), 1m, null, null, []),
            Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private sealed record Setup(int Year, CategoryDto Home, LineDto Water, LineDto Rates, User Member);

    private static RecordPaymentRequest Request(
        Setup setup,
        int month,
        decimal amount,
        string? note,
        params (Guid? LineId, Guid? CategoryId, decimal Amount)[] splits) =>
        new(
            PaymentKind.ExpensePayment,
            new DateOnly(setup.Year, month, 14),
            amount,
            setup.Member.Id.Value,
            note,
            [.. splits.Select(s => new PaymentSplitRequest(s.LineId, s.CategoryId, s.Amount))]);

    private async Task<Setup> SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        User member = await NewMemberAsync(factory);
        PayerDto[] payers = [new PayerDto(member.Id.Value, 100)];
        BeneficiaryDto household = new(Household: true);

        return new Setup(
            year,
            home,
            await AddLineAsync(client, year, home, "Water", LineDirection.Expense, payers, household),
            await AddLineAsync(client, year, home, "Rates", LineDirection.Expense, payers, household),
            member);
    }

    private static async Task<LineDto> AddLineAsync(
        HttpClient client,
        int year,
        CategoryDto category,
        string name,
        LineDirection direction,
        IReadOnlyList<PayerDto> payers,
        BeneficiaryDto beneficiary)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(category.Id, name, direction, LineType.Fixed, payers, beneficiary),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<PayslipDto> AddPayslipAsync(HttpClient client, int year, User owner)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/payslips", new CreatePayslipRequest(owner.Id.Value, "Main job"), Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PayslipDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<User> NewMemberAsync(PostgresTestWebApplicationFactory factory) =>
        UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Budget Test Member");

    private static Task<HttpResponseMessage> RecordAsync(HttpClient client, int year, RecordPaymentRequest request) =>
        client.PostAsJsonAsync($"/api/budgets/{year}/payments", request, Cancellation);

    private static ChangePaymentRequest ChangeOf(
        Setup setup,
        int month,
        decimal amount,
        string? note,
        params (Guid? LineId, Guid? CategoryId, decimal Amount)[] splits) =>
        new(
            PaymentKind.ExpensePayment,
            new DateOnly(setup.Year, month, 14),
            amount,
            null,
            note,
            [.. splits.Select(s => new PaymentSplitRequest(s.LineId, s.CategoryId, s.Amount))]);

    private static async Task<PaymentDto> RecordedAsync(HttpClient client, int year, RecordPaymentRequest request)
    {
        HttpResponseMessage response = await RecordAsync(client, year, request);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, int year, Guid paymentId, ChangePaymentRequest request) =>
        client.PutAsJsonAsync($"/api/budgets/{year}/payments/{paymentId}", request, Cancellation);

    private static Task<HttpResponseMessage> SortAsync(HttpClient client, int year, Guid paymentId, Guid splitId, Guid lineId) =>
        client.PutAsJsonAsync($"/api/budgets/{year}/payments/{paymentId}/splits/{splitId}", new SortSplitRequest(lineId), Cancellation);

    // Who the audit stamp says recorded the payment
    private static async Task<Guid> CreatedByAsync(PostgresTestWebApplicationFactory factory, Guid paymentId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Payment payment = await context.Payments.AsNoTracking().SingleAsync(p => p.Id == new PaymentId(paymentId), Cancellation);
        return payment.CreatedBy.ShouldNotBeNull().Value;
    }

    private static async Task<int> StoredSplitCountAsync(PostgresTestWebApplicationFactory factory, Guid paymentId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        return await context.Set<PaymentSplit>().CountAsync(split => split.PaymentId == new PaymentId(paymentId), Cancellation);
    }

    private static Task<HttpResponseMessage> NothingAsync(HttpClient client, int year, Guid lineId, int month) =>
        client.PostAsync($"/api/budgets/{year}/lines/{lineId}/months/{month}/nothing-this-month", null, Cancellation);

    private static async Task<IReadOnlyList<MonthPaymentDto>> ReadAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<IReadOnlyList<MonthPaymentDto>>(Json, Cancellation)).ShouldNotBeNull();
    }

    private static async Task<PaymentDefaultsDto> DefaultsAsync(HttpClient client, int year, string query)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/budgets/{year}/payments/defaults?{query}", Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<PaymentDefaultsDto>(Json, Cancellation)).ShouldNotBeNull();
    }

    // The signed-in member's ID, from the one place the API says who is signed in
    private static async Task<Guid> SignedInMemberAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.GetAsync("/auth/user", Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return Guid.Parse(document.RootElement.GetProperty("id").GetString()!);
    }

    private static async Task<int> StoredCountAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Payments.CountAsync(payment => payment.Date.Year == year, Cancellation);
    }
}
