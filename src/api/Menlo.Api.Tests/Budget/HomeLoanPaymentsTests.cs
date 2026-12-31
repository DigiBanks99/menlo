using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Statements;
using Menlo.Api.Tests.Ui;
using Menlo.Application.Budget;
using Menlo.Application.Receipts;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// Payments on the home loan's lines plan the loan again wherever they are recorded, and so do the months that pass,
/// against a real PostgreSQL database. The household owes R1 000 000 at the end of last December, with 240 months left, and
/// it is 15 January unless a test says otherwise.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel([GlobalVariablesInTests.Key, "Receipts", "Statements"])]
public sealed class HomeLoanPaymentsTests(PostgresApiFixture fixture) : TestFixture
{
    private const decimal Repayment = 9_983.80m;
    private const string Less = "Your home loan repayment is planned at";

    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task APaymentTypedInChangedMovedAndRemovedPlansTheLoanAgainEachTime()
    {
        await using LoanHousehold loan = await StartAsync();
        string payments = $"/api/budgets/{loan.Year}/payments";

        PaymentDto paid = await loan.Home.TypeInAsync(loan.Extra, new DateOnly(loan.Year, 1, 10), 20_000m);
        decimal recorded = await loan.RepaymentInAsync(2);
        (await loan.Client.PutAsJsonAsync($"{payments}/{paid.Id}", loan.Change(loan.Extra, 10_000m), Cancellation)).EnsureSuccessStatusCode();
        decimal changed = await loan.RepaymentInAsync(2);
        (await loan.Client.PutAsJsonAsync($"{payments}/{paid.Id}", loan.Change(loan.Home.Groceries, 10_000m), Cancellation)).EnsureSuccessStatusCode();
        decimal moved = await loan.RepaymentInAsync(2);
        (await loan.Client.PutAsJsonAsync($"{payments}/{paid.Id}", loan.Change(loan.Extra, 20_000m), Cancellation)).EnsureSuccessStatusCode();
        decimal movedBack = await loan.RepaymentInAsync(2);
        HttpResponseMessage removed = await loan.Client.HtmxAsync(HttpMethod.Delete, $"/budgets/{loan.Year}/payments/{paid.Id}");

        recorded.ShouldBeInRange(Repayment - 202m, Repayment - 198m);
        changed.ShouldBeInRange(Repayment - 102m, Repayment - 98m);
        moved.ShouldBe(Repayment);
        movedBack.ShouldBe(recorded);
        removed.Triggers().ShouldContain("Payment removed. Your home loan repayment is planned at R\\u00A09\\u00A0984 from February.");
        (await loan.RepaymentInAsync(2)).ShouldBe(Repayment);
    }

    [Test]
    public async Task AnUnsortedPaymentCountsOnceItIsSortedOntoTheLine()
    {
        await using LoanHousehold loan = await StartAsync();
        PaymentDto unsorted = await loan.Home.PostAsync<PaymentDto>(
            $"/api/budgets/{loan.Year}/payments",
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(loan.Year, 1, 10), 20_000m, loan.Home.Member, null, [new PaymentSplitRequest(null, loan.ExtraCategory, 20_000m)]));
        decimal before = await loan.RepaymentInAsync(2);

        HttpResponseMessage sorted = await loan.Client.HtmxAsync(
            HttpMethod.Post,
            $"/budgets/{loan.Year}/categories/{loan.ExtraCategory}/months/1/payments/{unsorted.Id}/splits/{unsorted.Splits.Single().Id}/sort",
            new Dictionary<string, string> { ["line"] = loan.Extra.ToString() });

        before.ShouldBe(Repayment);
        sorted.Triggers().ShouldContain($"Payment sorted. {Less}");
        (await loan.RepaymentInAsync(2)).ShouldBeLessThan(Repayment - 190m);
    }

    [Test]
    public async Task ASlipOnTheExtraPaymentsPlansTheLoanAgain()
    {
        await using LoanHousehold loan = await StartAsync();
        Guid receipt = await loan.AddReceiptAsync(20_000m);
        ReceiptCheckAnswer check = (await loan.Client.GetFromJsonAsync<ReceiptCheckAnswer>($"/api/budgets/{loan.Year}/receipts/{receipt}/check", Cancellation))!;

        (await loan.Client.PostAsJsonAsync($"/api/budgets/{loan.Year}/receipts/{receipt}/payment", check.Payment, Cancellation)).EnsureSuccessStatusCode();

        (await loan.RepaymentInAsync(2)).ShouldBeLessThan(Repayment - 190m);
    }

    [Test]
    public async Task EveryRowOfAStatementCountsAndTheMessageSaysTheNewRepayment()
    {
        await using LoanHousehold loan = await StartAsync();
        string url = await loan.Home.UploadAsync(loan.Home.Cheque("January", lastDay: 14)
            .Row("09 Jan", "Bond Extra", "5,000.00")
            .Row("10 Jan", "Bond Extra Two", "7,000.00"));
        await loan.Home.PutOnAsync(url, 1, loan.Extra);
        await loan.Home.PutOnAsync(url, 2, loan.Extra);

        HttpResponseMessage confirmed = await loan.Home.ConfirmAsync(url);

        confirmed.Triggers().ShouldContain($"2 payments recorded. {Less}");
        (await loan.RepaymentInAsync(2)).ShouldBeInRange(Repayment - 122m, Repayment - 118m);
    }

    [Test]
    public async Task APlannedExtraPaymentThatWasNotMadeRaisesWhatIsOwedOnTheNightlyRunAndTheSecondRunSavesNothing()
    {
        await using LoanHousehold loan = await StartAsync();
        await loan.Home.PlanAsync(loan.Extra, 1, 20_000m);
        decimal planned = await loan.RepaymentInAsync(2);
        await using PostgresTestWebApplicationFactory february = loan.On(2, 1);
        IAgentRunner agent = february.Services.GetRequiredService<IAgentRunner>();

        await agent.RunAsync(loan.Year, Cancellation);
        decimal after = await loan.RepaymentInAsync(2);
        string version = await loan.VersionAsync();
        await agent.RunAsync(loan.Year, Cancellation);

        planned.ShouldBeLessThan(Repayment - 190m);
        after.ShouldBe(Repayment);
        (await loan.VersionAsync()).ShouldBe(version);
    }

    [Test]
    public async Task AnExtraPaymentStagedInAProposalIsPreviewedAndChangesThePlanOnlyWhenCommitted()
    {
        await using LoanHousehold loan = await StartAsync();
        ProposalDto proposal = await loan.Home.PostAsync<ProposalDto>($"/api/budgets/{loan.Year}/proposals", new CreateProposalRequest("Pay more"));
        await loan.InScopeAsync(async services => (await services.GetRequiredService<BudgetProposalHandlers>().StageAsync(
            loan.Year,
            proposal.Id,
            new StageProposalChangeRequest(ProposalChangeKind.Override, loan.Extra, Month: 1, Amount: 20_000m),
            Cancellation)).IsSuccess.ShouldBeTrue());

        PlanDto preview = (await loan.Client.GetFromJsonAsync<PlanDto>($"/api/budgets/{loan.Year}/plan?proposals={proposal.Id}", Cancellation))!;
        decimal before = await loan.RepaymentInAsync(2);
        (await loan.Client.PostAsync($"/api/budgets/{loan.Year}/proposals/{proposal.Id}/commit", null, Cancellation)).EnsureSuccessStatusCode();

        decimal previewed = loan.RepaymentIn(preview.Categories, 2);
        previewed.ShouldBeInRange(Repayment - 202m, Repayment - 198m);
        before.ShouldBe(Repayment);
        (await loan.RepaymentInAsync(2)).ShouldBe(previewed);
    }

    [Test]
    public async Task APaymentInDecemberChangesNextYearsLoan()
    {
        await using LoanHousehold loan = await StartAsync();
        (await loan.Client.PostAsync($"/api/budgets/{loan.Year}/copy", null, Cancellation)).EnsureSuccessStatusCode();
        decimal before = (await loan.ReadAsync(loan.Year + 1)).Owed;
        await using PostgresTestWebApplicationFactory december = loan.On(12, 15);
        using HttpClient client = await december.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        (await client.PostAsJsonAsync(
            $"/api/budgets/{loan.Year}/payments",
            new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(loan.Year, 12, 10), 20_000m, loan.Home.Member, null, [new PaymentSplitRequest(loan.Extra, null, 20_000m)]),
            Cancellation)).EnsureSuccessStatusCode();

        (await loan.ReadAsync(loan.Year + 1)).Owed.ShouldBeInRange(before - 20_200m, before - 20_000m);
    }

    [Test]
    public async Task TwoMembersRecordExtraPaymentsAtOnceAndTheSecondIsRefused()
    {
        await using LoanHousehold loan = await StartAsync();

        await loan.InScopeAsync(async second =>
        {
            await second.GetRequiredService<IBudgetContext>().LoadBudgetAsync(loan.Year, Cancellation);
            await loan.Home.TypeInAsync(loan.Extra, new DateOnly(loan.Year, 1, 10), 1_000m);

            Exception refused = await Should.ThrowAsync<Exception>(() => second.GetRequiredService<PaymentHandlers>().RecordAsync(
                loan.Year,
                new RecordPaymentRequest(PaymentKind.ExpensePayment, new DateOnly(loan.Year, 1, 11), 2_000m, loan.Home.Member, null, [new PaymentSplitRequest(loan.Extra, null, 2_000m)]),
                Cancellation));

            BudgetConflicts.IsConflict(refused).ShouldBeTrue();
        });

        (await loan.Home.PaymentsAsync(loan.Extra, month: 1)).ShouldHaveSingleItem().SplitAmount.ShouldBe(1_000m);
    }

    private async Task<LoanHousehold> StartAsync()
    {
        StatementHousehold home = await StatementHousehold.StartAsync(fixture, now: HomeLoanInTests.January);
        await GlobalVariablesInTests.ClearAsync(home.Services);
        await GlobalVariablesInTests.AddInterestAsync(home.Services, 10.5m, new DateOnly(home.Year - 1, 6, 1));
        Dictionary<string, string> form = HomeLoanInTests.Form(new HomeLoanBudget(home.Year, home.Member, home.Food, home.Groceries, home.Transport));
        form["extraPayments"] = "new";
        (await home.Client.HtmxAsync(HttpMethod.Post, $"/budgets/{home.Year}/home-loan", form)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        PlanDto plan = await home.PlanAsync();
        PlanLineDto Line(string name) => plan.Categories.SelectMany(category => category.Lines).Single(line => line.Name == name);

        return new LoanHousehold(fixture, home, Line("Interest").Id, Line("Capital").Id, Line("Extra payments").Id, plan.Categories.Single(category => category.Name == "Repayment").Id);
    }

    private sealed record ReceiptCheckAnswer(RecordPaymentRequest Payment);

    private sealed class LoanHousehold(PostgresApiFixture fixture, StatementHousehold home, Guid interest, Guid capital, Guid extra, Guid extraCategory) : IAsyncDisposable
    {
        public StatementHousehold Home => home;

        public HttpClient Client => home.Client;

        public int Year => home.Year;

        public Guid Extra => extra;

        public Guid ExtraCategory => extraCategory;

        public PostgresTestWebApplicationFactory On(int month, int day) =>
            fixture.CreateFactory(BudgetOn, new DateTimeOffset(Year, month, day, 10, 0, 0, TimeSpan.Zero));

        public ChangePaymentRequest Change(Guid line, decimal amount) =>
            new(PaymentKind.ExpensePayment, new DateOnly(Year, 1, 10), amount, home.Member, null, [new PaymentSplitRequest(line, null, amount)]);

        /// <summary>What the plan holds for the interest and the capital together in a month.</summary>
        public async Task<decimal> RepaymentInAsync(int month) => RepaymentIn((await home.PlanAsync()).Categories, month);

        public decimal RepaymentIn(IEnumerable<PlanCategoryDto> categories, int month) =>
            categories.SelectMany(category => category.Lines).Where(line => line.Id == interest || line.Id == capital).Sum(line => line.Months[month - 1]);

        public async Task<HomeLoanDto> ReadAsync(int year)
        {
            using IServiceScope scope = home.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<BudgetHomeLoanHandlers>().GetAsync(year, Cancellation)).ShouldNotBeNull().Loan.ShouldNotBeNull();
        }

        public async Task<string> VersionAsync()
        {
            using IServiceScope scope = home.Services.CreateScope();
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BudgetAggregate budget = (await context.LoadBudgetAsync(Year, Cancellation)).ShouldNotBeNull();
            return context.VersionOf(budget);
        }

        public async Task InScopeAsync(Func<IServiceProvider, Task> work)
        {
            using IServiceScope scope = home.Services.CreateScope();
            await work(scope.ServiceProvider);
        }

        /// <summary>A slip that was read, with all of it on the extra payments line.</summary>
        public async Task<Guid> AddReceiptAsync(decimal amount)
        {
            Money total = Money.Create(amount, "ZAR").Value;
            ReceiptLine item = new("Extra payment", total);
            Receipt receipt = Receipt.Send(Year, new UserId(home.Member), HomeLoanInTests.January(Year), [[1]], null).Value;
            receipt.StartReading();
            receipt.Read(new ReceiptReading(total, new DateOnly(Year, 1, 10), "Bank", false, [item], null, false)
            {
                Splits = [new ProposedSplit(new LineId(extra), null, total, [item])]
            });
            await InScopeAsync(async services =>
            {
                IReceiptContext context = services.GetRequiredService<IReceiptContext>();
                context.Receipts.Add(receipt);
                await context.SaveChangesAsync(Cancellation);
            });

            return receipt.Id.Value;
        }

        public async ValueTask DisposeAsync()
        {
            await GlobalVariablesInTests.ClearAsync(home.Services);
            await home.DisposeAsync();
        }
    }
}
