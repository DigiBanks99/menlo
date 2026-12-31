using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Ui.Settings;

/// <summary>
/// An interest rate that is entered, corrected or removed in Settings after the home loan was set up: R1 000 000 with 240
/// months left at 10.50%, on 15 January of the budget's year.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class InterestRateChangedTests(PostgresApiFixture fixture) : TestFixture
{
    private const string Kind = "interest-rate";
    private const string RepaymentSentence = "Your home loan repayment is planned at";

    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task EnteringCorrectingAndRemovingARateEachPlansTheLoanAgain()
    {
        await using Household household = await StartAsync();
        decimal[] before = await household.RepaymentsAsync();

        HttpResponseMessage entered = await household.Client.AddFigureAsync(Kind, "10.25", $"{household.Year}-06-01");
        decimal[] afterEntry = await household.RepaymentsAsync();
        Guid id = await household.LatestRateAsync();
        HttpResponseMessage corrected = await household.Client.CorrectFigureAsync(id, "10.75", $"{household.Year}-06-01");
        decimal[] afterCorrection = await household.RepaymentsAsync();
        HttpResponseMessage removed = await household.Client.RemoveFigureAsync(id);

        ItShouldPlanJuneAndLaterAtTheLowerRepayment();
        corrected.Toast().ShouldContain($"{RepaymentSentence} {Rand(afterCorrection[5])} from June. That is {Rand(Whole(afterCorrection[5]) - Whole(afterEntry[5]))} a month more.");
        afterCorrection[5].ShouldBeGreaterThan(before[5]);
        removed.Toast().ShouldContain($"{RepaymentSentence} R 9 984 from June. That is {Rand(Whole(afterCorrection[5]) - 9_984m)} a month less.");
        (await household.RepaymentsAsync()).ShouldBe(before);

        void ItShouldPlanJuneAndLaterAtTheLowerRepayment()
        {
            before.ShouldAllBe(amount => amount == 9_983.80m);
            entered.StatusCode.ShouldBe(HttpStatusCode.OK);
            entered.Toast().ShouldContain(
                $"{RepaymentSentence} {Rand(afterEntry[5])} from June. That is {Rand(9_984m - Whole(afterEntry[5]))} a month less.");
            afterEntry.Take(5).ShouldAllBe(amount => amount == 9_983.80m);
            afterEntry.Skip(5).ShouldAllBe(amount => amount == afterEntry[5]);
            afterEntry[5].ShouldBeInRange(9_810m, 9_825m);
        }
    }

    [Test]
    public async Task TheRentalUnitCarriesItsShareOfTheNewInterest()
    {
        await using Household household = await StartAsync(rentalPercent: 30);

        (await household.Client.AddFigureAsync(Kind, "9", $"{household.Year}-06-01")).EnsureSuccessStatusCode();

        IReadOnlyList<decimal> interest = await household.InterestAsync();
        RentalTaxYearDto taxYear = (await household.Client.GetFromJsonAsync<RentalTaxYearDto>(
            $"/api/rental-units/{household.Unit}/tax-years/{household.Year}", Json, Cancellation)).ShouldNotBeNull();
        interest[6].ShouldBeLessThan(interest[4] - 1_000m);
        taxYear.Months.Take(10).Select(month => month.Amount).ShouldBe([.. interest.Skip(2).Select(amount => -((amount * 0.3m) + 300m))]);
    }

    [Test]
    public async Task ARateFromAPastDateChangesNoMonthThatIsOverAlsoWithTheBudgetSwitchedOff()
    {
        await using Household household = await StartAsync();
        PlanDto before = await household.Client.PlanAsync(household.Year);

        await using PostgresTestWebApplicationFactory later = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" }, new DateTimeOffset(household.Year, 4, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await later.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        HttpResponseMessage response = await client.AddFigureAsync(Kind, "10", $"{household.Year}-02-01");

        PlanDto after = await household.Client.PlanAsync(household.Year);
        response.Toast().ShouldContain($"{RepaymentSentence} {Rand(Household.Repayments(after)[3])} from April.");
        foreach (string line in new[] { "Interest", "Capital" })
        {
            Household.Line(after, line).Months.Take(3).ShouldBe(Household.Line(before, line).Months.Take(3));
            Household.Line(after, line).Months[3].ShouldNotBe(Household.Line(before, line).Months[3]);
        }
    }

    [Test]
    public async Task ARateForNextJanuaryChangesOnlyNextYearsBudget()
    {
        await using Household household = await StartAsync();
        int next = household.Year + 1;
        (await household.Client.PostAsync($"/api/budgets/{household.Year}/copy", null, Cancellation)).EnsureSuccessStatusCode();
        decimal[] before = await household.RepaymentsAsync();

        HttpResponseMessage response = await household.Client.AddFigureAsync(Kind, "9.5", $"{next}-01-01");

        decimal[] after = await household.RepaymentsAsync(next);
        response.Toast().ShouldContain($"{RepaymentSentence} {Rand(after[0])} from January {next}.");
        after[0].ShouldBeLessThan(before[11] - 500m);
        (await household.RepaymentsAsync()).ShouldBe(before);
    }

    [Test]
    public async Task ARateFromThisYearMovesNextYearsStartInTheSameSaveWithOneSentence()
    {
        await using Household household = await StartAsync();
        int next = household.Year + 1;
        (await household.Client.PostAsync($"/api/budgets/{household.Year}/copy", null, Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage response = await household.Client.AddFigureAsync(Kind, "9.5", $"{household.Year}-06-01");

        HomeLoanDto nextLoan = await household.LoanAsync(next);
        nextLoan.Owed.ShouldBe((await household.LoanAsync(household.Year)).Months[^1].OwedAtEnd);
        nextLoan.Rate.ShouldBe(9.5m);
        (await household.RepaymentsAsync(next))[0].ShouldBeLessThan(9_500m);
        response.Toast().Split(RepaymentSentence).Length.ShouldBe(2);
        response.Toast().ShouldContain("from June.");
    }

    [Test]
    public async Task WhenSomeoneElseChangesTheBudgetAtTheSameTimeTheRateIsNotSavedEither()
    {
        await using Household household = await StartAsync();

        HttpResponseMessage response = await SettingsInTests.WhileABudgetChangesAsync(
            household.Services, household.Year, () => household.Client.AddFigureAsync(Kind, "9", $"{household.Year}-06-01"));

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        IHtmlDocument form = await response.DocumentAsync();
        form.Body!.TextContent.ShouldContain("Someone else changed the budget at the same time. Nothing was saved. Try again.");
        form.ByTestId("global-variable-percent").GetAttribute("value").ShouldBe("9");
        (await household.RatesAsync()).ShouldHaveSingleItem().Value.Value.ShouldBe(InterestRate.Create(10.5m).Value);
        (await household.RepaymentsAsync()).ShouldAllBe(amount => amount == 9_983.80m);
    }

    [Test]
    [Arguments("inflation-rate", true)]
    [Arguments(Kind, false)]
    public async Task AnotherVariableOrABudgetWithoutALoanChangesNothingAndSaysNothing(string kind, bool withLoan)
    {
        await using Household household = await StartAsync(withLoan);
        PlanDto before = await household.Client.PlanAsync(household.Year);

        HttpResponseMessage response = await household.Client.AddFigureAsync(kind, "4", $"{household.Year}-01-01");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Toast().ShouldNotContain("repayment");
        PlanDto after = await household.Client.PlanAsync(household.Year);
        Lines(after).ShouldBe(Lines(before));

        static IEnumerable<(string, string)> Lines(PlanDto plan) =>
            plan.Categories.SelectMany(category => category.Lines).Select(line => (line.Name, string.Join(' ', line.Months)));
    }

    [Test]
    public async Task WithoutTheOnlyRateTheLoanKeepsItsPlanAndItsPageSaysThatThereIsNone()
    {
        await using Household household = await StartAsync();
        IHtmlDocument with = await household.PageAsync();

        HttpResponseMessage removed = await household.Client.RemoveFigureAsync(await household.LatestRateAsync());
        IHtmlDocument without = await household.PageAsync();

        with.FindByTestId("home-loan-no-rate").ShouldBeNull();
        removed.Toast().ShouldNotContain("repayment");
        (await household.RepaymentsAsync()).ShouldAllBe(amount => amount == 9_983.80m);
        without.ByTestId("home-loan-no-rate").TextContent.ShouldContain("There is no interest rate in Settings. The home loan keeps the plan it had at 10.50%.");
        without.ByTestId("home-loan-settings").GetAttribute("href").ShouldBe("/settings/global-variables");
        without.ByTestId("home-loan-figures").TextContent.ShouldContain("Last interest rate, since");
    }

    private static decimal Whole(decimal amount) => decimal.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static string Rand(decimal amount) => Menlo.Ui.Utilities.MoneyFormat.WholeRand(amount).Replace('\u00a0', ' ');

    private async Task<Household> StartAsync(bool withLoan = true, int? rentalPercent = null)
    {
        int year = TestYears.NextWithTheYearAfter();
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, HomeLoanInTests.January(year));
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        HomeLoanBudget budget = await HomeLoanInTests.CreateAsync(factory.Services, year);
        Dictionary<string, string> form = HomeLoanInTests.Form(budget);
        Guid? unit = null;
        if (rentalPercent is { } percent)
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            unit = (await scope.ServiceProvider.GetRequiredService<RentalUnitHandlers>().CreateAsync($"Cottage {Guid.NewGuid():N}", Cancellation)).Value.Id;
            form["rentalUnitId"] = unit.Value.ToString();
            form["rentalPercent"] = $"{percent}";
        }

        if (withLoan)
        {
            (await client.HtmxAsync(HttpMethod.Post, budget.Url, form)).EnsureSuccessStatusCode();
        }

        return new Household(factory, client, budget, unit);
    }

    private sealed class Household(PostgresTestWebApplicationFactory factory, HttpClient client, HomeLoanBudget budget, Guid? unit) : IAsyncDisposable
    {
        public HttpClient Client => client;

        public IServiceProvider Services => factory.Services;

        public int Year => budget.Year;

        public Guid? Unit => unit;

        public static PlanLineDto Line(PlanDto plan, string name) => plan.Categories.SelectMany(category => category.Lines).Single(line => line.Name == name);

        public static decimal[] Repayments(PlanDto plan) =>
            [.. Line(plan, "Interest").Months.Zip(Line(plan, "Capital").Months, (interest, capital) => interest + capital)];

        public async Task<decimal[]> RepaymentsAsync(int? year = null) => Repayments(await client.PlanAsync(year ?? Year));

        public async Task<IReadOnlyList<decimal>> InterestAsync() => Line(await client.PlanAsync(Year), "Interest").Months;

        public async Task<IHtmlDocument> PageAsync() => await (await client.GetAsync(budget.Url, Cancellation)).DocumentAsync();

        public async Task<HomeLoanDto> LoanAsync(int year)
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<BudgetHomeLoanHandlers>().GetAsync(year, Cancellation)).ShouldNotBeNull().Loan.ShouldNotBeNull();
        }

        public async Task<IReadOnlyList<GlobalVariableEntry>> RatesAsync()
        {
            await using AsyncServiceScope scope = Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IGlobalVariables>().HistoryAsync(GlobalVariableKind.InterestRate, Cancellation);
        }

        public async Task<Guid> LatestRateAsync() => (await RatesAsync())[0].Id.Value;

        public async ValueTask DisposeAsync()
        {
            await GlobalVariablesInTests.ClearAsync(Services);
            client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
