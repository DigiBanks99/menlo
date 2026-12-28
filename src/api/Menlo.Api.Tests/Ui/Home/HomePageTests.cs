using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Ui.Home;

/// <summary>
/// The home page against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class HomePageTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task GivenAMonthThatIsOverItsPlan_WhenOpeningHome()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory =
            fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = factory.CreateClient();
        HomeMonth month = await HomeMonth.CreateAsync(factory.Services, year, 7);
        await month.PlanAsync("Work", "Side job", LineDirection.Income, 12_000);
        await month.PlanAsync("Car", "Fuel", LineDirection.Expense, 3_000);
        await month.PlanAsync("Home", "Electricity", LineDirection.Expense, 1_000);
        await month.PlanAsync("Home", "Water", LineDirection.Expense, 500);
        await month.PlanAsync("Home", "Garden", LineDirection.Expense, 500);
        await month.PlanAsync("Groceries", "Food", LineDirection.Expense, 2_000);
        await month.PayAsync("Fuel", 3_600);
        await month.PayAsync("Electricity", 1_100);
        await month.PayAsync("Water", 550);
        await month.PayAsync("Garden", 530);
        await month.PayAsync("Food", 200);
        await month.PayUnsortedAsync("Groceries", 1_810);

        HttpResponseMessage response = await client.GetAsync("/", Cancellation);
        IHtmlDocument document = await response.DocumentAsync();

        ItShouldSayWhichMonthItIs();
        ItShouldShowTheHouseholdsRealFigures();
        ItShouldListTheThreeLargestEffectsAndTheRestAsOne();
        ItShouldHaveNoneOfTheOldContent();

        void ItShouldSayWhichMonthItIs()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            document.QuerySelectorAll("h1").ShouldHaveSingleItem().TextContent.ShouldBe($"July {year}");
            document.ByTestId("home-days-left").TextContent.ShouldBe("16 days left");
        }

        void ItShouldShowTheHouseholdsRealFigures()
        {
            document.ByTestId("home-judgement").TextContent.ShouldBe("Worse than plan");
            document.ByTestId("home-expected-net").QuerySelector(".mnl-stat__value")!.TextContent.ShouldBe(MoneyFormat.WholeRand(4_210));
            document.ByTestId("home-expected-net").GetAttribute("data-tone").ShouldBe("warning");
            document.ByTestId("home-planned-net").QuerySelector(".mnl-stat__value")!.TextContent.ShouldBe(MoneyFormat.WholeRand(5_000));
            document.ByTestId("home-planned-net").HasAttribute("data-tone").ShouldBeFalse();
        }

        void ItShouldListTheThreeLargestEffectsAndTheRestAsOne()
        {
            IElement difference = document.ByTestId("home-difference");
            difference.QuerySelector("p")!.TextContent.ShouldBe($"{MoneyFormat.WholeRand(790)} less than planned");
            difference.QuerySelectorAll("li").Select(row => (row.Children[0].TextContent, row.Children[1].TextContent)).ShouldBe(
            [
                ("Fuel", MoneyFormat.WholeRand(-600)),
                ("Electricity", MoneyFormat.WholeRand(-100)),
                ("Water", MoneyFormat.WholeRand(-50)),
                ("and 2 more", MoneyFormat.WholeRand(-40))
            ]);
        }

        void ItShouldHaveNoneOfTheOldContent()
        {
            foreach (string old in new[] { "Household dashboard", "Feature highlights", "household snapshot", "7 650", "36%" })
            {
                document.Body!.TextContent.ShouldNotContain(old, Case.Insensitive);
            }
        }
    }

    // Fuel is shared, so Ben's R1 000 for it is R500 worse for him and R500 better for Anna, and the household is as planned
    [Test]
    public async Task GivenAMemberWhoPaidForBoth_WhenChoosingWhoseMonthToSee()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory =
            fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        HomeMonth month = await HomeMonth.CreateAsync(factory.Services, year, 7);
        await month.PlanAsync("Work", "Side job", LineDirection.Income, 6_000);
        await month.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await month.PayAsync("Fuel", 1_000, month.Ben);
        string flat = $"Flat {Guid.NewGuid():N}";
        (await client.PostAsJsonAsync("/api/rental-units", new CreateRentalUnitRequest(flat), Cancellation)).StatusCode.ShouldBe(HttpStatusCode.Created);

        IHtmlDocument household = await (await client.GetAsync("/", Cancellation)).DocumentAsync();
        IHtmlDocument ben = await (await client.GetAsync($"/?view={month.Ben}", Cancellation)).DocumentAsync();

        ItShouldListTheHouseholdFirstAndThenTheMembersByName();
        ItShouldShowEveryonesJudgement();
        ItShouldShowTheMembersFigures();
        await ItShouldShowTheHouseholdForAnythingElse();

        void ItShouldListTheHouseholdFirstAndThenTheMembersByName()
        {
            string[] names = [.. ChoicesIn(household).Select(choice => choice.ByTestId("home-view-name").TextContent)];
            names[0].ShouldBe("Household");
            names.Skip(1).ShouldBe(names.Skip(1).Order(StringComparer.OrdinalIgnoreCase));
            names.ShouldNotContain("Whole plan");
            names.ShouldNotContain(flat);
        }

        void ItShouldShowEveryonesJudgement()
        {
            JudgementOf(household, "/").ShouldBe(("On plan", "success"));
            JudgementOf(household, $"/?view={month.Anna}").ShouldBe(("Better than plan", "info"));
            JudgementOf(household, $"/?view={month.Ben}").ShouldBe(("Well worse than plan", "error"));
        }

        void ItShouldShowTheMembersFigures()
        {
            ben.ByTestId("home-view-current").TextContent.ShouldBe("Ben");
            ben.ByTestId("home-judgement").TextContent.ShouldBe("Well worse than plan");
            ben.ByTestId("home-expected-net").TextContent.ShouldContain(MoneyFormat.WholeRand(-1_000));
            ben.ByTestId("home-planned-net").TextContent.ShouldContain(MoneyFormat.WholeRand(-500));
            ben.QuerySelectorAll("[data-testid='home-view'][aria-current='true']").ShouldHaveSingleItem().GetAttribute("href").ShouldBe($"/?view={month.Ben}");
        }

        async Task ItShouldShowTheHouseholdForAnythingElse()
        {
            foreach (string view in new[] { "household", "rental", Guid.NewGuid().ToString() })
            {
                IHtmlDocument other = await (await client.GetAsync($"/?view={view}", Cancellation)).DocumentAsync();
                other.ByTestId("home-view-current").TextContent.ShouldBe("Household");
                other.ByTestId("home-expected-net").TextContent.ShouldContain(MoneyFormat.WholeRand(5_000));
            }
        }

        static IEnumerable<IElement> ChoicesIn(IHtmlDocument document) => document.QuerySelectorAll("[data-testid='home-view']");

        static (string Judgement, string? Tone) JudgementOf(IHtmlDocument document, string url)
        {
            IElement choice = ChoicesIn(document).Single(choice => choice.GetAttribute("href") == url);
            return (choice.ByTestId("home-view-judgement").TextContent, choice.QuerySelector(".mnl-dot")!.GetAttribute("data-tone"));
        }
    }

    [Test]
    public async Task GivenAYearWithoutABudget_WhenOpeningHome()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory =
            fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 7, 15, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = factory.CreateClient();

        IHtmlDocument document = await (await client.GetAsync("/", Cancellation)).DocumentAsync();

        ItShouldOfferToCreateOne();
        ItShouldShowNoFigures();

        void ItShouldOfferToCreateOne()
        {
            document.ByTestId("home-empty").TextContent.ShouldContain($"There is no budget for {year}");
            IElement create = document.ByTestId("home-create-budget");
            create.TextContent.Trim().ShouldBe($"Create the {year} budget");
            create.GetAttribute("href").ShouldBe($"/budgets?year={year}");
        }

        void ItShouldShowNoFigures()
        {
            document.FindByTestId("home-banner").ShouldBeNull();
            document.FindByTestId("home-view-picker").ShouldBeNull();
            document.ByTestId("home-region").TextContent.ShouldNotContain("R\u00a0");
        }
    }

    // South Africa is two hours ahead of UTC
    [Test]
    [Arguments(21, 59, "June", "Last day")]
    [Arguments(22, 0, "July", "30 days left")]
    public async Task GivenMidnightInSouthAfrica_WhenOpeningHome(int hour, int minute, string month, string daysLeft)
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory earlier =
            fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 6, 15, 10, 0, 0, TimeSpan.Zero));
        await using PostgresTestWebApplicationFactory factory =
            fixture.CreateFactory(BudgetOn, new DateTimeOffset(year, 6, 30, hour, minute, 0, TimeSpan.Zero));
        using HttpClient client = factory.CreateClient();
        HomeMonth plan = await HomeMonth.CreateAsync(earlier.Services, year, 6);
        await plan.PlanAsync("Work", "Side job", LineDirection.Income, 12_000);
        await plan.PlanAsync("Car", "Fuel", LineDirection.Expense, 1_000);
        await plan.PayAsync("Fuel", 6_000);

        IHtmlDocument document = await (await client.GetAsync("/", Cancellation)).DocumentAsync();

        ItShouldShowTheMonthItIsThere();

        // Fuel is overspent in June only
        void ItShouldShowTheMonthItIsThere()
        {
            document.ByTestId("home-month").TextContent.ShouldBe($"{month} {year}");
            document.ByTestId("home-days-left").TextContent.ShouldBe(daysLeft);
            document.ByTestId("home-judgement").TextContent.ShouldBe(month == "June" ? "Well worse than plan" : "On plan");
        }
    }
}
