using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Ui.Settings;

/// <summary>
/// An inflation figure that is entered, corrected or removed in Settings after the budget of its January was made.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class InflationCorrectedTests(PostgresApiFixture fixture) : TestFixture
{
    private const string PageUrl = "/settings/global-variables";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AFigureEnteredAfterACopyWithoutOneRaisesOnlyTheTickedLines()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: null);
        (await household.CopyAsync(household.Groceries, household.Service)).EnsureSuccessStatusCode();
        int next = household.Year + 1;

        HttpResponseMessage response = await AddAsync(household, "inflation-rate", "4.5", $"{next}-01-01");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ToastOf(response).ShouldContain(
            $"Inflation rate of 4.50% saved, from 1 January {next}. 2 lines in the {next} budget changed, R 3 532.50 more for the year.");
        (await household.LineAsync(next, "Groceries")).Months.ShouldAllBe(amount => amount == 6270m);
        PlanLineDto service = await household.LineAsync(next, "Car service");
        (service.Months[2], service.Months[8]).ShouldBe((4180m, 2612.5m));
        (await household.LineAsync(next, "Insurance")).Months[0].ShouldBe(1272m);
        (await household.LineAsync(household.Year, "Groceries")).Months.ShouldAllBe(amount => amount == 6000m);
    }

    [Test]
    public async Task ACorrectedAndThenARemovedFigurePlansTheLinesAgain()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: null);
        int next = household.Year + 1;
        Guid id = await GlobalVariablesInTests.AddInflationAsync(household.Services, 5m, new DateOnly(next, 1, 1));
        (await household.CopyAsync(household.Groceries)).EnsureSuccessStatusCode();

        HttpResponseMessage corrected = await CorrectAsync(household, id, "4.5", $"{next}-01-01");
        IReadOnlyList<decimal> afterCorrection = (await household.LineAsync(next, "Groceries")).Months;
        HttpResponseMessage removed = await RemoveAsync(household, id);
        IReadOnlyList<decimal> afterRemoval = (await household.LineAsync(next, "Groceries")).Months;

        ToastOf(corrected).ShouldContain(
            $"Inflation rate corrected: 4.50% from 1 January {next}. 1 line in the {next} budget changed, R 360 less for the year.");
        afterCorrection.ShouldAllBe(amount => amount == 6270m);
        ToastOf(removed).ShouldContain(
            $"Inflation rate of 4.50% removed. 1 line in the {next} budget changed, R 3 240 less for the year.");
        afterRemoval.ShouldAllBe(amount => amount == 6000m);
    }

    [Test]
    public async Task ACorrectionToThisYearReachesNextYearToo()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: null, years: 3);
        int next = household.Year + 1;
        int last = household.Year + 2;
        Guid id = await GlobalVariablesInTests.AddInflationAsync(household.Services, 5m, new DateOnly(next, 1, 1));
        await GlobalVariablesInTests.AddInflationAsync(household.Services, 6m, new DateOnly(last, 1, 1));
        (await household.CopyAsync(household.Groceries)).EnsureSuccessStatusCode();
        (await household.Client.PostAsJsonAsync($"/api/budgets/{next}/copy", new CopyBudgetRequest(null), Cancellation)).EnsureSuccessStatusCode();

        // March of the year in the middle: that is this year now
        await using PostgresTestWebApplicationFactory later = fixture.CreateFactory(
            new Dictionary<string, string?> { ["Features:Budget"] = "false" }, new DateTimeOffset(next, 3, 10, 10, 0, 0, TimeSpan.Zero));
        using HttpClient client = await later.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        HttpResponseMessage response = await CorrectAsync(client, id, "4.5", $"{next}-01-01");

        ToastOf(response).ShouldContain(
            $"1 line in the {next} budget changed, R 300 less for the year. 1 line in the {last} budget changed, R 381.60 less for the year.");
        await using AsyncServiceScope scope = later.Services.CreateAsyncScope();
        PlanDto plan = (await scope.ServiceProvider.GetRequiredService<BudgetPlanHandlers>().GetAsync(next, Cancellation))!;
        PlanLineDto middle = plan.Categories.SelectMany(category => category.Lines).Single(line => line.Name == "Groceries");
        middle.Months.ShouldBe([6300m, 6300m, .. Enumerable.Repeat(6270m, 10)]);
        middle.Inflation!.Rises.ShouldBe([new LineRiseDto(3, 6270m, 6000m, 4.5m)]);
        (await household.LineAsync(last, "Groceries")).Months.ShouldAllBe(amount => amount == 6646.2m);
    }

    [Test]
    [Arguments("inflation-rate", "06-01")]
    [Arguments("interest-rate", "01-01")]
    public async Task AFigureFromLaterInTheYearOrOfAnotherVariableChangesNoBudget(string kind, string from)
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        (await household.CopyAsync(household.Groceries)).EnsureSuccessStatusCode();
        int next = household.Year + 1;

        HttpResponseMessage response = await AddAsync(household, kind, "9", $"{next}-{from}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ToastOf(response).ShouldNotContain("budget");
        (await household.LineAsync(next, "Groceries")).Months.ShouldAllBe(amount => amount == 6300m);
    }

    [Test]
    public async Task ASalaryIncreaseChangesNoneOfTheLines()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        (await household.CopyAsync(household.Groceries)).EnsureSuccessStatusCode();
        Guid member = await GlobalVariablesInTests.AddMemberAsync(household.Services, "Salary Member");

        await GlobalVariablesInTests.AddSalaryAsync(household.Services, new DateOnly(household.Year + 1, 1, 1), (member, 1, 9m));

        (await household.LineAsync(household.Year + 1, "Groceries")).Months.ShouldAllBe(amount => amount == 6300m);
    }

    [Test]
    public async Task WhenSomeoneElseChangesTheBudgetAtTheSameTimeNothingIsSaved()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: null);
        int next = household.Year + 1;
        Guid id = await GlobalVariablesInTests.AddInflationAsync(household.Services, 5m, new DateOnly(next, 1, 1));
        (await household.CopyAsync(household.Groceries)).EnsureSuccessStatusCode();
        string version = await VersionAsync(household.Client, id);

        HttpResponseMessage corrected = await WhileTheBudgetChangesAsync(household, () => CorrectAsync(household.Client, id, "4.5", $"{next}-01-01", version));
        HttpResponseMessage removed = await WhileTheBudgetChangesAsync(household, () => RemoveAsync(household, id));

        const string Message = "Someone else changed the budget at the same time. Nothing was saved. Try again.";
        corrected.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        IHtmlDocument form = await corrected.DocumentAsync();
        form.Body!.TextContent.ShouldContain(Message);
        form.ByTestId("global-variable-percent").GetAttribute("value").ShouldBe("4.5");
        removed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await removed.DocumentAsync()).ByTestId("global-variable-problem").TextContent.Trim().ShouldBe(Message);
        (await FiguresAsync(household)).ShouldBe([5m]);
        (await household.LineAsync(next, "Groceries")).Months.ShouldAllBe(amount => amount == 6300m);

        (await CorrectAsync(household.Client, id, "4.5", $"{next}-01-01", version)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await household.LineAsync(next, "Groceries")).Months.ShouldAllBe(amount => amount == 6270m);
    }

    // The other change isn't committed when the save starts, so the save finds the budget as it read it and has to wait
    private static async Task<HttpResponseMessage> WhileTheBudgetChangesAsync(InflationHousehold household, Func<Task<HttpResponseMessage>> save)
    {
        string connection = household.Services.GetRequiredService<IConfiguration>().GetConnectionString("menlo")!;
        await using NpgsqlConnection other = new(connection);
        await other.OpenAsync(Cancellation);
        await using NpgsqlTransaction transaction = await other.BeginTransactionAsync(Cancellation);
        await using (NpgsqlCommand change = new($"UPDATE budget.budgets SET modified_at = now() WHERE year = {household.Year + 1}", other, transaction))
        {
            (await change.ExecuteNonQueryAsync(Cancellation)).ShouldBe(1);
        }

        Task<HttpResponseMessage> saving = save();
        await using NpgsqlConnection watch = new(connection);
        await watch.OpenAsync(Cancellation);
        await using NpgsqlCommand waiting = new($"SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE {other.ProcessID} = ANY (pg_blocking_pids(pid)))", watch);
        while (await waiting.ExecuteScalarAsync(Cancellation) is not true)
        {
            saving.IsCompleted.ShouldBeFalse();
            await Task.Delay(20, Cancellation);
        }

        await transaction.CommitAsync(Cancellation);
        return await saving;
    }

    private static async Task<decimal[]> FiguresAsync(InflationHousehold household)
    {
        await using AsyncServiceScope scope = household.Services.CreateAsyncScope();
        return
        [
            .. (await scope.ServiceProvider.GetRequiredService<IGlobalVariables>().HistoryAsync(GlobalVariableKind.InflationRate, Cancellation))
                .Select(entry => ((InflationRate)entry.Value.Value!).Percent)
        ];
    }

    private static Task<HttpResponseMessage> AddAsync(InflationHousehold household, string kind, string percent, string countsFrom) =>
        household.Client.HtmxAsync(
            HttpMethod.Post,
            $"{PageUrl}/{kind}/values",
            new Dictionary<string, string> { ["percent"] = percent, ["countsFrom"] = countsFrom });

    private static Task<HttpResponseMessage> CorrectAsync(InflationHousehold household, Guid id, string percent, string countsFrom) =>
        CorrectAsync(household.Client, id, percent, countsFrom);

    private static async Task<HttpResponseMessage> CorrectAsync(HttpClient client, Guid id, string percent, string countsFrom, string? version = null) =>
        await client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/values/{id}", new Dictionary<string, string>
        {
            ["version"] = version ?? await VersionAsync(client, id),
            ["percent"] = percent,
            ["countsFrom"] = countsFrom
        });

    private static async Task<HttpResponseMessage> RemoveAsync(InflationHousehold household, Guid id) =>
        await household.Client.HtmxAsync(
            HttpMethod.Post,
            $"{PageUrl}/values/{id}/remove",
            new Dictionary<string, string> { ["version"] = await VersionAsync(household.Client, id) });

    private static async Task<string> VersionAsync(HttpClient client, Guid id) =>
        (await (await client.HtmxAsync(HttpMethod.Get, $"{PageUrl}/values/{id}/edit")).DocumentAsync()).QuerySelector("input[name='version']")!.GetAttribute("value")!;

    // The header is JSON, which writes the space that doesn't break a line as an escape
    private static string ToastOf(HttpResponseMessage response) =>
        System.Text.RegularExpressions.Regex.Unescape(response.Triggers()).Replace('\u00a0', ' ');
}
