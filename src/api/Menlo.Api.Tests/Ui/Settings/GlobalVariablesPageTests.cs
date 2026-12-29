using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Ui.Settings;

/// <summary>
/// The global variables section of Settings over HTTP, on 15 March 2027.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class GlobalVariablesPageTests(PostgresApiFixture fixture) : TestFixture
{
    private const string PageUrl = "/settings/global-variables";

    private static readonly DateTimeOffset MidMarch = new(2027, 3, 15, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private async Task<PostgresTestWebApplicationFactory> StartAsync(bool budget = true)
    {
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = budget ? "true" : "false" },
            MidMarch);
        await GlobalVariablesInTests.ClearAsync(factory.Services);
        return factory;
    }

    private static Dictionary<string, string> Typed(string percent, string countsFrom) =>
        new() { ["percent"] = percent, ["countsFrom"] = countsFrom };

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task SettingsIsTheLastItemInTheMenuAndOpensAtTheFirstSection(bool budget)
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync(budget);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        HttpResponseMessage settings = await client.GetAsync("/settings", Cancellation);
        HttpResponseMessage response = await client.GetAsync(PageUrl, Cancellation);
        IHtmlDocument page = await response.DocumentAsync();

        settings.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        settings.Headers.Location!.OriginalString.ShouldBe(PageUrl);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        IElement item = page.ByTestId("mnl-nav").QuerySelectorAll("li a").Last();
        item.TextContent.Trim().ShouldBe("Settings");
        item.GetAttribute("aria-current").ShouldBe("page");
        page.ByTestId($"mnl-settings-section-{PageUrl}").GetAttribute("aria-current").ShouldBe("page");
    }

    [Test]
    public async Task TheSectionShowsTodaysValueTheNextOneAndWhichHaveNone()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 11m, new DateOnly(2026, 1, 1));
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, new DateOnly(2027, 1, 1));
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.25m, new DateOnly(2027, 6, 1));
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 9m, new DateOnly(2027, 9, 1));
        using HttpClient client = factory.CreateClient();

        IHtmlDocument page = await (await client.GetAsync(PageUrl, Cancellation)).DocumentAsync();

        IElement interest = page.ByTestId("global-variable-interest-rate");
        interest.QuerySelector("h3")!.TextContent.ShouldBe("Interest rate");
        interest.ByTestId("global-variable-value").TextContent.ShouldBe("10.50%");
        interest.ByTestId("global-variable-since").TextContent.ShouldBe("Since 1 January 2027");
        interest.ByTestId("global-variable-coming").TextContent.ShouldBe("From 1 June 2027: 10.25%");
        interest.ByTestId("global-variable-change").TextContent.Trim().ShouldBe("Change");
        IElement inflation = page.ByTestId("global-variable-inflation-rate");
        inflation.ByTestId("global-variable-none").TextContent.ShouldBe("No value yet");
        inflation.FindByTestId("global-variable-value").ShouldBeNull();
        inflation.FindByTestId("global-variable-coming").ShouldBeNull();
        inflation.ByTestId("global-variable-change").TextContent.Trim().ShouldBe("Add");
        inflation.ByTestId("global-variable-change").GetAttribute("aria-label").ShouldBe("Add the inflation rate");
    }

    [Test]
    public async Task TheFormIsEmptyWithTheDateOnTheFirstOfNextMonth()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = factory.CreateClient();

        IHtmlDocument panel = await (await client.HtmxAsync(HttpMethod.Get, $"{PageUrl}/inflation-rate/new")).DocumentAsync();

        panel.ByTestId("global-variable-panel").QuerySelector("h2")!.TextContent.ShouldBe("Inflation rate");
        panel.ByTestId("global-variable-percent").GetAttribute("value").ShouldBeNullOrEmpty();
        panel.ByTestId("global-variable-counts-from").GetAttribute("value").ShouldBe("2027-04-01");
    }

    [Test]
    [Arguments("10.25", "2027-06-01", "Interest rate of 10.25% saved, from 1 June 2027.")]
    [Arguments(" 10,25 % ", "2027-06-01", "Interest rate of 10.25% saved, from 1 June 2027.")]
    [Arguments("9", "2027-03-15", "Interest rate of 9.00% saved, from 15 March 2027.")]
    public async Task SavingAnswersWithTheSectionAndAToast(string percent, string countsFrom, string toast)
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, new DateOnly(2027, 1, 1));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/interest-rate/values", Typed(percent, countsFrom));
        IElement interest = (await response.DocumentAsync()).ByTestId("global-variable-interest-rate");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Triggers().ShouldContain(toast);
        response.Triggers().ShouldContain("mnl:close-panel");
        response.Headers.GetValues("HX-Retarget").ShouldBe(["#global-variables"]);
        response.Headers.GetValues("HX-Reswap").ShouldBe(["outerHTML"]);
        if (countsFrom == "2027-06-01")
        {
            // Today's value stays until the new one starts
            interest.ByTestId("global-variable-value").TextContent.ShouldBe("10.50%");
            interest.ByTestId("global-variable-coming").TextContent.ShouldBe("From 1 June 2027: 10.25%");
        }
        else
        {
            interest.ByTestId("global-variable-value").TextContent.ShouldBe("9.00%");
            interest.FindByTestId("global-variable-coming").ShouldBeNull();
        }
    }

    [Test]
    [Arguments("interest-rate", "", "2027-06-01", "percent", "Enter a percentage, such as 10.25.")]
    [Arguments("interest-rate", "ten", "2027-06-01", "percent", "Enter a percentage, such as 10.25.")]
    [Arguments("interest-rate", "1,000.5", "2027-06-01", "percent", "Enter a percentage, such as 10.25.")]
    [Arguments("interest-rate", "-1", "2027-06-01", "percent", "Enter a percentage from 0 to 100, with at most two decimals.")]
    [Arguments("inflation-rate", "-100.5", "2027-06-01", "percent", "Enter a percentage from -100 to 100, with at most two decimals.")]
    [Arguments("inflation-rate", "4,125", "2027-06-01", "percent", "Enter a percentage from -100 to 100, with at most two decimals.")]
    [Arguments("interest-rate", "10", "", "countsFrom", "Choose the date it counts from.")]
    [Arguments("interest-rate", "10", "2027-02-30", "countsFrom", "Choose the date it counts from.")]
    [Arguments("interest-rate", "10", "2027-01-01", "countsFrom", "There is already a value from 1 January 2027. Choose another date.")]
    public async Task AValueThatIsntAllowedComesBackWithWhatIsWrong(string kind, string percent, string countsFrom, string field, string message)
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, new DateOnly(2027, 1, 1));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/{kind}/values", Typed(percent, countsFrom));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        response.Headers.Contains("HX-Retarget").ShouldBeFalse();
        form.ByTestId($"error-{field}").TextContent.ShouldBe(message);
        form.QuerySelectorAll("[data-testid^='error-']").Length.ShouldBe(1);
        form.QuerySelector("#percent")!.GetAttribute("value").ShouldBe(percent);
    }

    [Test]
    public async Task SomeoneWhoCanOnlyViewSeesTheValuesButCantAddOne()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        await GlobalVariablesInTests.AddInterestAsync(factory.Services, 10.5m, new DateOnly(2027, 1, 1));
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(now: MidMarch, role: "Menlo.Reader");
        using HttpClient client = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await client.GetAsync(PageUrl, Cancellation)).DocumentAsync();
        HttpResponseMessage form = await client.HtmxAsync(HttpMethod.Get, $"{PageUrl}/interest-rate/new");
        HttpResponseMessage save = await client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/interest-rate/values", Typed("9", "2027-06-01"));

        page.ByTestId("global-variable-value").TextContent.ShouldBe("10.50%");
        page.ByTestId("global-variables").QuerySelectorAll("button").ShouldBeEmpty();
        form.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        save.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await InterestAsync(factory, new DateOnly(2027, 6, 1))).ShouldBe(10.5m);
    }

    [Test]
    public async Task AVariableThatDoesntExistIsntFound()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        (await client.HtmxAsync(HttpMethod.Get, $"{PageUrl}/exchange-rate/new")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/exchange-rate/values", Typed("9", "2027-06-01"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task EnteringAValueLeavesTheBudgetAsItWas()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        int year = TestYears.Next();
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation)).EnsureSuccessStatusCode();
        string before = await client.GetStringAsync($"/api/budgets/{year}", Cancellation);

        (await client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/interest-rate/values", Typed("9", $"{year}-01-01"))).EnsureSuccessStatusCode();

        (await client.GetStringAsync($"/api/budgets/{year}", Cancellation)).ShouldBe(before);
    }

    private static async Task<decimal?> InterestAsync(PostgresTestWebApplicationFactory factory, DateOnly on)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IGlobalVariables>().GetAsync<InterestRate>(on, Cancellation))?.Value.Percent;
    }
}
