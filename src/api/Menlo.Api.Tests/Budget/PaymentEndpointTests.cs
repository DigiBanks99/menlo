using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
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
