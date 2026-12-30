using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Ui.Settings;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using System.Net;

namespace Menlo.Api.Tests.Ui.Settings;

/// <summary>
/// The salary increase in Settings over HTTP, on 15 March 2027. The database has members of other tests too, so each test
/// looks only at its own.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class SalaryIncreasePageTests(PostgresApiFixture fixture) : TestFixture
{
    private const string PageUrl = "/settings/global-variables";
    private const string FormUrl = $"{PageUrl}/salary-increase/new";
    private const string AddUrl = $"{PageUrl}/salary-increase/values";

    private static readonly DateOnly ThisYear = new(2027, 1, 1);
    private static readonly DateOnly NextYear = new(2028, 1, 1);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private async Task<PostgresTestWebApplicationFactory> StartAsync()
    {
        PostgresTestWebApplicationFactory factory = fixture.CreateFactory(now: new DateTimeOffset(2027, 3, 15, 10, 0, 0, TimeSpan.Zero));
        await GlobalVariablesInTests.ClearAsync(factory.Services);
        return factory;
    }

    // Two members whose names keep them in this order
    private static async Task<(Guid Anna, Guid Ben)> TwoMembersAsync(PostgresTestWebApplicationFactory factory) =>
        (await GlobalVariablesInTests.AddMemberAsync(factory.Services, "Anna"), await GlobalVariablesInTests.AddMemberAsync(factory.Services, "Ben"));

    private static async Task<IHtmlDocument> OpenAsync(HttpClient client, string url) =>
        await (await client.HtmxAsync(HttpMethod.Get, url)).DocumentAsync();

    // What the browser sends for the form as it stands, with one more field for the button that was pressed
    private static List<KeyValuePair<string, string>> Fields(IParentNode form, params (string Name, string Value)[] more) =>
    [
        .. form.QuerySelectorAll("input[name], select[name]").Select(field => KeyValuePair.Create(
            field.GetAttribute("name")!,
            field is IHtmlSelectElement select ? select.Value : field.GetAttribute("value") ?? string.Empty)),
        .. more.Select(field => KeyValuePair.Create(field.Name, field.Value))
    ];

    private static List<KeyValuePair<string, string>> Typed(string countsFrom, params (Guid Member, string Month, string Percent)[] increases) =>
    [
        .. increases.SelectMany((increase, position) => new[]
        {
            KeyValuePair.Create($"increases[{position}].member", increase.Member.ToString()),
            KeyValuePair.Create($"increases[{position}].month", increase.Month),
            KeyValuePair.Create($"increases[{position}].percent", increase.Percent)
        }),
        KeyValuePair.Create("countsFrom", countsFrom)
    ];

    // Types another percentage over the one there is
    private static void Fill(List<KeyValuePair<string, string>> fields, string old, string percent)
    {
        int at = fields.FindIndex(field => field.Key.EndsWith("].percent", StringComparison.Ordinal) && field.Value == old);
        fields[at] = KeyValuePair.Create(fields[at].Key, percent);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string url, List<KeyValuePair<string, string>> fields)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Add("HX-Request", "true");
        return await client.SendAsync(request, Cancellation);
    }

    private static string[] Rows(IParentNode form, Guid member) =>
    [
        .. form.ByTestId($"salary-member-{member}").QuerySelectorAll("[data-testid='salary-increase-row']").Select(row =>
            $"{((IHtmlSelectElement)row.ByTestId("salary-increase-month")).SelectedOptions[0].TextContent} {row.ByTestId("salary-increase-percent").GetAttribute("value")}")
    ];

    [Test]
    public async Task ThePageShowsEachMembersIncreasesAndNoneForTheOthers()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        (Guid anna, _) = await TwoMembersAsync(factory);
        Guid carla = await GlobalVariablesInTests.AddMemberAsync(factory.Services, $"Carla {Guid.NewGuid():N}");
        string dirkName = $"Dirk {Guid.NewGuid():N}";
        await GlobalVariablesInTests.AddMemberAsync(factory.Services, dirkName);
        await GlobalVariablesInTests.AddSalaryAsync(factory.Services, ThisYear, (carla, 7, 6m), (carla, 1, 5.5m), (anna, 3, 4m));
        await GlobalVariablesInTests.AddSalaryAsync(factory.Services, NextYear, (anna, 3, 2m));
        using HttpClient client = factory.CreateClient();

        IElement salary = (await OpenAsync(client, PageUrl)).ByTestId("global-variable-salary-increase");
        Dictionary<string, string> members = salary.QuerySelectorAll("[data-testid='global-variable-member']")
            .DistinctBy(row => row.QuerySelector("dt")!.TextContent)
            .ToDictionary(row => row.QuerySelector("dt")!.TextContent, row => row.QuerySelector("dd")!.TextContent);

        salary.FindByTestId("global-variable-value").ShouldBeNull();
        salary.ByTestId("global-variable-since").TextContent.ShouldBe("Since 1 January 2027");
        salary.ByTestId("global-variable-coming").TextContent.ShouldBe("From 1 January 2028: Anna: March 2%");
        members.Single(member => member.Key.StartsWith("Carla", StringComparison.Ordinal)).Value.ShouldBe("January 5.5%, July 6%");
        members[dirkName].ShouldBe("None");
    }

    [Test]
    public async Task TheFormStartsWithTodaysIncreasesFromTheFirstOfNextYear()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        (Guid anna, Guid ben) = await TwoMembersAsync(factory);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        IHtmlDocument empty = await OpenAsync(client, FormUrl);
        await GlobalVariablesInTests.AddSalaryAsync(factory.Services, ThisYear, (anna, 1, 5m), (anna, 7, 6m), (ben, 3, 4m));

        IHtmlDocument form = await OpenAsync(client, FormUrl);

        empty.QuerySelectorAll("[data-testid='salary-increase-row']").ShouldBeEmpty();
        empty.QuerySelectorAll("[autofocus]").ShouldHaveSingleItem().GetAttribute("data-testid").ShouldBe("salary-increase-add");
        Rows(form, anna).ShouldBe(["January 5", "July 6"]);
        Rows(form, ben).ShouldBe(["March 4"]);
        form.ByTestId("global-variable-counts-from").GetAttribute("value").ShouldBe("2028-01-01");
        form.QuerySelectorAll("[autofocus]").ShouldHaveSingleItem().ShouldBe(form.QuerySelector("[data-testid='salary-increase-month']"));

        // Changing one member keeps the other's
        List<KeyValuePair<string, string>> fields = Fields(form);
        Fill(fields, "4", "4,5");
        HttpResponseMessage response = await PostAsync(client, AddUrl, fields);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Triggers().ShouldContain("Salary increase saved, from 1 January 2028.");
        SalaryIncrease saved = (await GlobalVariablesInTests.SalaryAsync(factory.Services, NextYear))!;
        saved.For(new UserId(anna), 7).ShouldBe(6m);
        saved.For(new UserId(ben), 3).ShouldBe(4.5m);
        (await GlobalVariablesInTests.SalaryAsync(factory.Services, NextYear.AddDays(-1)))!.For(new UserId(ben), 3).ShouldBe(4m);
    }

    [Test]
    public async Task AddingAndRemovingAnIncreaseKeepWhatWasTypedAndSaveNothing()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        (Guid anna, Guid ben) = await TwoMembersAsync(factory);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage added = await PostAsync(client, AddUrl, [.. Typed("2027-05-01", (anna, "1", "five"), (ben, "3", "4")), KeyValuePair.Create("addTo", anna.ToString())]);
        IHtmlDocument form = await added.DocumentAsync();

        added.StatusCode.ShouldBe(HttpStatusCode.OK);
        Rows(form, anna).ShouldBe(["January five", "February "]);
        Rows(form, ben).ShouldBe(["March 4"]);
        form.ByTestId("global-variable-counts-from").GetAttribute("value").ShouldBe("2027-05-01");
        form.QuerySelectorAll("[data-testid^='error-']").ShouldBeEmpty();
        IElement focused = form.QuerySelectorAll("[autofocus]").ShouldHaveSingleItem();
        ((IHtmlSelectElement)focused).Value.ShouldBe("2");

        string first = form.ByTestId($"salary-member-{anna}").ByTestId("salary-increase-remove").GetAttribute("value")!;
        IHtmlDocument fewer = await (await PostAsync(client, AddUrl, Fields(form, ("removeAt", first)))).DocumentAsync();

        Rows(fewer, anna).ShouldBe(["February "]);
        Rows(fewer, ben).ShouldBe(["March 4"]);
        fewer.QuerySelectorAll("[autofocus]").ShouldHaveSingleItem().GetAttribute("value").ShouldBe(anna.ToString());
        (await GlobalVariablesInTests.SalaryAsync(factory.Services, NextYear)).ShouldBeNull();
    }

    [Test]
    public async Task AMemberWithAnIncreaseInEveryMonthGetsNoMore()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        (Guid anna, _) = await TwoMembersAsync(factory);
        await GlobalVariablesInTests.AddSalaryAsync(factory.Services, ThisYear, [.. Enumerable.Range(1, 12).Select(month => (anna, month, 1m))]);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument form = await OpenAsync(client, FormUrl);
        IHtmlDocument again = await (await PostAsync(client, AddUrl, Fields(form, ("addTo", anna.ToString())))).DocumentAsync();

        form.ByTestId($"salary-member-{anna}").FindByTestId("salary-increase-add").ShouldBeNull();
        Rows(again, anna).Length.ShouldBe(12);
    }

    [Test]
    [Arguments("7", "0", "0% is no increase. Enter another percentage, or remove the month.")]
    [Arguments("7", "", "Enter a percentage, such as 5.")]
    [Arguments("7", "101", "Enter a percentage from -100 to 100, with at most two decimals.")]
    [Arguments("13", "5", "Choose a month.")]
    [Arguments("1", "6", "January is here twice. Choose another month.")]
    public async Task AnIncreaseThatIsntAllowedComesBackWithWhatIsWrong(string month, string percent, string message)
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        (Guid anna, _) = await TwoMembersAsync(factory);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await PostAsync(client, AddUrl, Typed("2028-01-01", (anna, "1", "5"), (anna, month, percent)));
        IHtmlDocument form = await response.DocumentAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        IElement error = form.QuerySelectorAll("[data-testid^='error-']").ShouldHaveSingleItem();
        error.TextContent.ShouldBe(message);
        IElement field = form.GetElementById("increase-1")!;
        field.GetAttribute("aria-describedby").ShouldBe(error.Id);
        field.GetAttribute("value").ShouldBe(percent);
        form.QuerySelectorAll("[autofocus]").ShouldHaveSingleItem().Id.ShouldBe("month-1");
        (await GlobalVariablesInTests.SalaryAsync(factory.Services, NextYear)).ShouldBeNull();
    }

    [Test]
    public async Task AnEmptyFormAndSomeoneWhoIsntAMemberAreRefused()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        (Guid anna, _) = await TwoMembersAsync(factory);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage empty = await PostAsync(client, AddUrl, Typed("2028-01-01"));
        HttpResponseMessage stranger = await PostAsync(client, AddUrl, Typed("2028-01-01", (Guid.NewGuid(), "2", "3"), (anna, "1", "5")));
        IHtmlDocument strangerForm = await stranger.DocumentAsync();

        empty.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await empty.DocumentAsync()).ByTestId("global-variable-problem").TextContent.ShouldContain("Give at least one member an increase.");
        stranger.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        strangerForm.ByTestId("global-variable-problem").TextContent.ShouldContain("someone who isn't a member");
        Rows(strangerForm, anna).ShouldBe(["January 5"]);
        (await GlobalVariablesInTests.SalaryAsync(factory.Services, NextYear)).ShouldBeNull();
    }

    [Test]
    public async Task ItHasAHistoryWhereItIsCorrectedAndRemoved()
    {
        await using PostgresTestWebApplicationFactory factory = await StartAsync();
        (Guid anna, Guid ben) = await TwoMembersAsync(factory);
        await GlobalVariablesInTests.AddSalaryAsync(factory.Services, ThisYear.AddYears(-1), (anna, 1, 5m));
        Guid id = await GlobalVariablesInTests.AddSalaryAsync(factory.Services, ThisYear, (anna, 1, 6m), (ben, 3, 4m));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IElement salary = (await OpenAsync(client, $"{PageUrl}?history=salary-increase")).ByTestId("global-variable-salary-increase");
        salary.QuerySelectorAll("[data-testid='history-value']").Select(value => value.TextContent)
            .ShouldBe(["Anna: January 6%; Ben: March 4%", "Anna: January 5%"]);
        salary.ByTestId("history-edit").GetAttribute("aria-label").ShouldBe("Edit the salary increase from 1 January 2027");

        // Adding a row to a correction keeps its version, so it can be saved afterwards
        IHtmlDocument form = await OpenAsync(client, $"{PageUrl}/values/{id}/edit");
        IHtmlDocument more = await (await PostAsync(client, $"{PageUrl}/values/{id}", Fields(form, ("addTo", ben.ToString())))).DocumentAsync();
        List<KeyValuePair<string, string>> fields = Fields(more);
        Fill(fields, string.Empty, "2");
        HttpResponseMessage corrected = await PostAsync(client, $"{PageUrl}/values/{id}", fields);

        corrected.StatusCode.ShouldBe(HttpStatusCode.OK);
        corrected.Triggers().ShouldContain("Salary increase corrected, from 1 January 2027.");
        (await GlobalVariablesInTests.SalaryAsync(factory.Services, ThisYear))!.Increases.Count.ShouldBe(3);

        IHtmlDocument question = await OpenAsync(client, $"{PageUrl}/values/{id}/edit?remove=true");
        question.ByTestId("global-variable-remove-question").TextContent.ShouldBe("Remove the salary increase from 1 January 2027?");
        question.ByTestId("global-variable-remove-afterwards").TextContent.ShouldBe("From then on, the one from 1 January 2026 counts again.");
        HttpResponseMessage removed = await PostAsync(client, $"{PageUrl}/values/{id}/remove", Fields(question));

        removed.Triggers().ShouldContain("Salary increase removed.");
        (await GlobalVariablesInTests.SalaryAsync(factory.Services, ThisYear))!.For(new UserId(anna), 1).ShouldBe(5m);
    }

    [Test]
    public void EveryVariableIsInSettingsOnce() =>
        GlobalVariableUi.All.Select(variable => variable.Kind).ShouldBe(Enum.GetValues<GlobalVariableKind>());
}
