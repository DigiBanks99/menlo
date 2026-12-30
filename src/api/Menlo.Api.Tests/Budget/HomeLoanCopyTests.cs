using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Ui;
using Menlo.Lib.Budget.Entities;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// A budget with a home loan copied to next year, and changed after that, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class HomeLoanCopyTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task NextYearStartsJanuaryWithWhatIsOwedAtTheEndOfDecember()
    {
        await using Setup setup = await SetupAsync();
        await GlobalVariablesInTests.AddInterestAsync(setup.Services, 9.5m, new DateOnly(setup.Year + 1, 6, 1));

        await setup.CopyAsync(setup.Year);
        HomeLoanDto now = await setup.LoanAsync(setup.Year);
        HomeLoanDto next = await setup.LoanAsync(setup.Year + 1);

        next.Owed.ShouldBe(now.Months[^1].OwedAtEnd);
        next.OwedAtEndOf.ShouldBe(new DateOnly(setup.Year, 12, 1));
        next.MonthsLeft.ShouldBe(228);
        next.Months.Count.ShouldBe(12);
        (next.Months[5].Interest + next.Months[5].Capital).ShouldBeLessThan(next.Months[4].Interest + next.Months[4].Capital - 500m);
    }

    [Test]
    public async Task TheChecklistLeavesTheLoansLinesOutAndThePageSaysTheLoanCarries()
    {
        await using Setup setup = await SetupAsync();

        CopyChecklistDto checklist = (await setup.Client.GetFromJsonAsync<CopyChecklistDto>($"/api/budgets/{setup.Year}/copy-checklist", Cancellation)).ShouldNotBeNull();
        string page = (await (await setup.Client.GetAsync($"/budgets/{setup.Year}/copy", Cancellation)).DocumentAsync()).DocumentElement.TextContent;

        checklist.ZeroLines.ShouldBeEmpty();
        page.ShouldContain("The home loan carries with its lines, and starts with what is owed at the end of December.");
    }

    [Test]
    public async Task AMonthTypedOverMovesTheStartOfTheYearsAfterItAndTakingItAwayMovesItBack()
    {
        await using Setup setup = await SetupAsync(years: 3);
        await setup.CopyAsync(setup.Year);
        await setup.CopyAsync(setup.Year + 1);
        HomeLoanDto before = await setup.LoanAsync(setup.Year + 2);
        string url = $"/api/budgets/{setup.Year}/lines/{setup.Capital}/overrides/6";

        (await setup.Client.PutAsJsonAsync(url, new OverrideRequest(50_000m), Cancellation)).EnsureSuccessStatusCode();
        HomeLoanDto next = await setup.LoanAsync(setup.Year + 1);
        HomeLoanDto last = await setup.LoanAsync(setup.Year + 2);
        HomeLoanDto now = await setup.LoanAsync(setup.Year);
        (await setup.Client.DeleteAsync(url, Cancellation)).EnsureSuccessStatusCode();

        next.Owed.ShouldBe(now.Months[^1].OwedAtEnd);
        last.Owed.ShouldBe(next.Months[^1].OwedAtEnd);
        last.Owed.ShouldBeLessThan(before.Owed - 40_000m);
        (await setup.LoanAsync(setup.Year + 2)).Owed.ShouldBe(before.Owed);
    }

    [Test]
    public async Task ACommittedProposalMovesNextYearsStart()
    {
        await using Setup setup = await SetupAsync();
        await setup.CopyAsync(setup.Year);
        using (IServiceScope scope = setup.Services.CreateScope())
        {
            BudgetProposalHandlers proposals = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
            Guid proposal = (await proposals.CreateAsync(setup.Year, new CreateProposalRequest("Pay more"), Cancellation)).Value.Id;
            (await proposals.StageAsync(
                setup.Year,
                proposal,
                new StageProposalChangeRequest(ProposalChangeKind.Override, setup.Capital, Month: 3, Amount: 20_000m),
                Cancellation)).IsSuccess.ShouldBeTrue();
            (await proposals.CommitAsync(setup.Year, proposal, Cancellation)).IsSuccess.ShouldBeTrue();
        }

        (await setup.LoanAsync(setup.Year + 1)).Owed.ShouldBe((await setup.LoanAsync(setup.Year)).Months[^1].OwedAtEnd);
    }

    [Test]
    public async Task SettingTheLoanUpAgainStartsNextYearsAgainWithItsRates()
    {
        await using Setup setup = await SetupAsync();
        await setup.CopyAsync(setup.Year);
        await GlobalVariablesInTests.AddInterestAsync(setup.Services, 9m, new DateOnly(setup.Year, 1, 1));
        await setup.RemoveAsync();
        Dictionary<string, string> form = HomeLoanInTests.Form(setup.Budget);
        form["owed"] = "800 000";
        form["categoryName"] = "Bond account";

        await setup.SetUpLoanAsync(form);
        HomeLoanDto now = await setup.LoanAsync(setup.Year);
        HomeLoanDto next = await setup.LoanAsync(setup.Year + 1);

        next.Owed.ShouldBe(now.Months[^1].OwedAtEnd);
        next.Owed.ShouldBeLessThan(800_000m);
        next.Rate.ShouldBe(9m);
    }

    private async Task<Setup> SetupAsync(int years = 2)
    {
        int year = years == 2 ? TestYears.NextWithTheYearAfter() : TestYears.NextWithTheYearsAround() - 1;
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(year));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Setup setup = new(factory, client, await HomeLoanInTests.CreateAsync(factory.Services, year));
        Dictionary<string, string> form = HomeLoanInTests.Form(setup.Budget);
        form["capital"] = setup.Capital.ToString();
        form["extraPayments"] = "new";
        await setup.SetUpLoanAsync(form);
        return setup;
    }

    // The loan's capital is on the line the budget has, Bond
    private sealed class Setup(PostgresTestWebApplicationFactory factory, HttpClient client, HomeLoanBudget budget) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public IServiceProvider Services => factory.Services;

        public HomeLoanBudget Budget => budget;

        public int Year => budget.Year;

        public Guid Capital => budget.Bond;

        public async Task SetUpLoanAsync(Dictionary<string, string> form) =>
            (await client.HtmxAsync(HttpMethod.Post, budget.Url, form)).EnsureSuccessStatusCode();

        public async Task RemoveAsync() =>
            (await client.HtmxAsync(HttpMethod.Post, $"{budget.Url}/remove")).EnsureSuccessStatusCode();

        public async Task CopyAsync(int year) =>
            (await client.PostAsync($"/api/budgets/{year}/copy", null, Cancellation)).EnsureSuccessStatusCode();

        public async Task<HomeLoanDto> LoanAsync(int year)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<BudgetHomeLoanHandlers>().GetAsync(year, Cancellation)).ShouldNotBeNull().Loan.ShouldNotBeNull();
        }

        public async ValueTask DisposeAsync()
        {
            await GlobalVariablesInTests.ClearAsync(factory.Services);
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
