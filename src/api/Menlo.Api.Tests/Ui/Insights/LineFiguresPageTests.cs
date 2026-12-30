using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Insights;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using System.Net;

namespace Menlo.Api.Tests.Ui.Insights;

/// <summary>
/// One line over the years, on the made-up household in October 2028.
/// </summary>
[ClassDataSource<InsightsFixture>(Shared = SharedType.PerTestSession)]
public sealed class LineFiguresPageTests(InsightsFixture insights) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheFiguresAreThoseOfTheStory()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();
        IHtmlDocument story = await PageAsync(factory, "/insights?year=2028&tab=thinking");
        Spaced(story.ByTestId("mnl-story-panel-open").TextContent)
            .ShouldContain("They cost R 7 722 a month, R 1 122 more than a year ago. That is 17%, and inflation was 4.5%.");

        IHtmlDocument page = await PageAsync(factory, MoreOn(story));

        page.Title.ShouldBe("Groceries · Menlo");
        page.ByTestId("line-figures-title").TextContent.ShouldBe("Groceries");
        FiguresOf(page).ShouldBe(["A month in 2028 R 7 722", "Change on 2027 +17%", "Inflation 4.5%"]);
        page.ByTestId("line-figures-back").GetAttribute("href").ShouldBe("/insights?year=2028&tab=thinking");
        page.QuerySelectorAll("[data-testid='line-figures-changes'] li").Select(change => Spaced(change.TextContent)).ShouldBe(
        [
            "January 2025: a new amount of R 6 200",
            "January 2026: a new amount of R 6 400",
            "January 2027: a new amount of R 6 600",
            "January 2028: a new amount of R 7 700"
        ]);
        page.QuerySelectorAll("[data-testid='mnl-chart-mark']").Length.ShouldBe(4);
    }

    [Test]
    public async Task TheTableHasEveryMonthAndSaysWhichIsNotComplete()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();

        IHtmlDocument page = await PageAsync(factory, MoreOn(await PageAsync(factory, "/insights?year=2028&tab=thinking")));

        List<string> rows = [.. page.QuerySelectorAll("[data-testid='line-figures-table'] tbody tr").Select(row => string.Join(' ', row.Children.Select(cell => Spaced(cell.TextContent))))];
        rows.Count.ShouldBe((4 * 12) + 9);
        rows[0].ShouldBe("January 2024 R 6 000.00 R 6 000.00");
        rows.Count(row => row.EndsWith("Not complete", StringComparison.Ordinal)).ShouldBe(1);
        page.ByTestId("line-figures-table").HasAttribute("open").ShouldBeFalse();
    }

    [Test]
    public async Task TheOtherLinesOfTheCategoryAndTheBudgetAreALinkAway()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();
        IHtmlDocument page = await PageAsync(factory, MoreOn(await PageAsync(factory, "/insights?year=2028&tab=thinking")));

        List<IElement> others = [.. page.QuerySelectorAll("[data-testid='line-figures-others'] a")];
        others.Select(other => other.TextContent).ShouldBe(["Household goods", "Take-aways"]);
        IHtmlDocument other = await PageAsync(factory, others[1].GetAttribute("href")!);
        other.ByTestId("line-figures-title").TextContent.ShouldBe("Take-aways");
        other.ByTestId("line-figures-back").GetAttribute("href").ShouldBe("/insights?year=2028&tab=thinking");

        string[] budget = page.ByTestId("line-figures-budget").GetAttribute("href")!.Split('#');
        (await PageAsync(factory, budget[0])).GetElementById(budget[1]).ShouldNotBeNull().TextContent.ShouldContain("Groceries");
    }

    [Test]
    public async Task AStoryAboutNoLineLinksToTheBudgetOfItsYear()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();

        IElement more = (await PageAsync(factory, "/insights?year=2028&tab=thinking&item=2")).ByTestId("mnl-story-panel-more");

        more.TextContent.Trim().ShouldBe("See the budget of 2028");
        more.GetAttribute("href").ShouldBe("/budgets?year=2028");
    }

    [Test]
    public async Task WithoutInflationThatFigureIsLeftOut()
    {
        IInflationRates none = Substitute.For<IInflationRates>();
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory(configureServices: services => services.Replace(ServiceDescriptor.Singleton(none)));

        // With no inflation nothing is said about groceries, so another story opens the page
        string url = MoreOn(await PageAsync(factory, "/insights?year=2028&tab=well"));

        FiguresOf(await PageAsync(factory, url)).ShouldNotContain(figure => figure.StartsWith("Inflation", StringComparison.Ordinal));
    }

    [Test]
    [Arguments("https://example.com/insights?year=2028")]
    [Arguments("//example.com/insights")]
    [Arguments("/insightsfake")]
    [Arguments("/insights/../settings")]
    [Arguments("")]
    public async Task AWayBackThatIsNotToInsightsIsIgnored(string from)
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();
        string line = MoreOn(await PageAsync(factory, "/insights?year=2028&tab=thinking")).Split('?')[0];

        (await PageAsync(factory, $"{line}?from={Uri.EscapeDataString(from)}")).ByTestId("line-figures-back").GetAttribute("href").ShouldBe("/insights");
    }

    [Test]
    public async Task AnUnknownLineIsNotFound()
    {
        await using PostgresTestWebApplicationFactory factory = insights.CreateFactory();
        using HttpClient client = factory.CreateClient();

        foreach (string line in new[] { Guid.NewGuid().ToString(), "groceries" })
        {
            (await client.GetAsync($"/insights/lines/{line}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    private static string MoreOn(IHtmlDocument page) => page.ByTestId("mnl-story-panel-more").GetAttribute("href")!;

    private static IEnumerable<string> FiguresOf(IHtmlDocument page) =>
        page.QuerySelectorAll("[data-testid='line-figures'] .mnl-stat").Select(figure => Spaced(figure.TextContent));

    private static string Spaced(string text) =>
        string.Join(' ', text.Replace('\u00a0', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static async Task<IHtmlDocument> PageAsync(PostgresTestWebApplicationFactory factory, string url)
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage response = await client.GetAsync(url, Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }
}
