using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;

namespace Menlo.Api.Tests.Ui.Insights;

/// <summary>
/// Insights on the made-up household, on 10 October 2028. The figures were added up from its database by hand, not by the
/// code under test.
/// </summary>
[ClassDataSource<InsightsFixture>(Shared = SharedType.PerTestSession)]
public sealed class InsightsPageTests(InsightsFixture insights) : TestFixture
{
    private static readonly WebApplicationFactoryClientOptions NoRedirects = new() { AllowAutoRedirect = false };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    [Arguments(2024, "You were on plan", "R 218 452", "R 214 852", "R 3 600", "Fuel R 3 600")]
    [Arguments(2025, "You were on plan", "R 223 791", "R 220 431", "R 3 360", "Fuel R 3 300, Household goods R 60")]
    [Arguments(2026, "You were on plan", "R 263 052", "R 265 552", "R 2 500", "House maintenance −R 6 100, Fuel R 3 600")]
    [Arguments(2027, "You were on plan", "R 292 372", "R 295 522", "R 3 150", "House maintenance −R 6 750, Fuel R 3 600")]
    [Arguments(2028, "You kept R 21 871 less than planned", "R 214 369", "R 236 240", "Worse than plan.", "Salary, Member B −R 7 935, Medical costs −R 5 600, Clothes −R 3 820, Trips −R 3 513")]
    public async Task EachYearShowsItsVerdict(int year, string title, string recorded, string planned, string reasons, string effects)
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();

        IHtmlDocument page = await PageAsync(factory, $"/insights?year={year}");

        TextOf(page, "insights-year-current").ShouldBe(year.ToString());
        TextOf(page, "insights-question").ShouldBe(year == 2028 ? "How are we doing this year?" : $"How did we do in {year}?");
        TextOf(page, "insights-title").ShouldBe(title);
        TextOf(page, "insights-reasons").ShouldContain(reasons);
        TextOf(page, "insights-recorded-net").ShouldContain(recorded);
        TextOf(page, "insights-planned-net").ShouldContain(planned);
        string.Join(", ", page.ByTestId("insights-effects").QuerySelectorAll("li").Select(row => Spaced(row.TextContent))).ShouldBe(effects);
    }

    [Test]
    public async Task ThisYearOpensFirstAndSaysWhereItEnds()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();

        foreach (string url in new[] { "/insights", "/insights?year=2031", "/insights?year=last" })
        {
            IHtmlDocument page = await PageAsync(factory, url);

            page.Title.ShouldBe("Insights · Menlo");
            TextOf(page, "insights-months").ShouldBe("January to September");
            page.FindByTestId("insights-waiting").ShouldBeNull();
            TextOf(page, "insights-reasons").ShouldBe(
                "Worse than plan. The largest reasons are Salary, Member B (−R 7 935), Medical costs (−R 5 600) and Clothes (−R 3 820). "
                + "At the pace of the last three months, the year ends about R 36 100 behind plan.");
        }
    }

    [Test]
    public async Task InANewYearTheLastOneOpensAndIsOver()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory(new DateTimeOffset(2029, 1, 3, 10, 0, 0, TimeSpan.Zero));

        IHtmlDocument page = await PageAsync(factory, "/insights");

        TextOf(page, "insights-question").ShouldBe("How did we do in 2028?");
        TextOf(page, "insights-reasons").ShouldBe(
            "Worse than plan. The largest reasons were Salary, Member B (−R 7 935), Medical costs (−R 5 600) and Clothes (−R 3 820).");
    }

    [Test]
    public async Task AMonthThatWaitsForAStatementIsNamedWithItsAccount()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();

        IHtmlDocument page = await PageAsync(factory, "/insights?year=2025");

        TextOf(page, "insights-months").ShouldBe("January to April and June to December");
        TextOf(page, "insights-waiting").ShouldBe("May waits for a statement: Member A's credit card.");
    }

    [Test]
    public async Task EveryYearCanBeChosenAndSaysHowItWent()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();

        IHtmlDocument page = await PageAsync(factory, "/insights");

        page.QuerySelectorAll("[data-testid='insights-year']").Select(year => (Spaced(year.TextContent), year.GetAttribute("href"))).ShouldBe(
        [
            ("2024 On plan", "/insights?year=2024"),
            ("2025 On plan", "/insights?year=2025"),
            ("2026 On plan", "/insights?year=2026"),
            ("2027 On plan", "/insights?year=2027"),
            ("2028 Worse than plan", "/insights?year=2028")
        ]);
        page.QuerySelectorAll("[data-testid='insights-year'] .mnl-dot").Select(dot => dot.GetAttribute("data-tone"))
            .ShouldBe(["success", "success", "success", "success", "warning"]);
    }

    [Test]
    public async Task WithNoCoveredMonthItSaysWhatItWaitsForAndShowsNoFigures()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateEmptyFactory();

        IHtmlDocument page = await PageAsync(factory, "/insights?year=2028");

        TextOf(page, "insights-empty").ShouldContain("Insights starts when the statements of every account for a month are imported and finished.");
        page.ByTestId("insights-statements").GetAttribute("href").ShouldBe("/statements");
        page.FindByTestId("insights-banner").ShouldBeNull();
        page.FindByTestId("insights-years").ShouldBeNull();
        page.ByTestId("insights-page").TextContent.ShouldNotContain("R\u00a0");
    }

    [Test]
    public async Task AReaderMayOpenItAndSomeoneWithoutABudgetRoleMayNot()
    {
        await using PostgresTestWebApplicationFactory reader = insights.CreateFactory(role: "Menlo.Reader");
        await using PostgresTestWebApplicationFactory other = insights.CreateFactory(role: "Menlo.Other");

        (await PageAsync(reader, "/insights")).FindByTestId("insights-banner").ShouldNotBeNull();

        HttpResponseMessage refused = await other.CreateClient(NoRedirects).GetAsync("/insights", Cancellation);
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await refused.DocumentAsync()).ByTestId("forbidden-page").ShouldNotBeNull();
    }

    private static async Task<IHtmlDocument> PageAsync(PostgresTestWebApplicationFactory factory, string url)
    {
        using HttpClient client = factory.CreateClient(NoRedirects);
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        return await response.DocumentAsync();
    }

    private static string TextOf(IHtmlDocument page, string testId) => Spaced(page.ByTestId(testId).TextContent);

    // A row of text as it reads, with ordinary spaces
    private static string Spaced(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
