using AngleSharp.Html.Dom;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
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
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AFigureEnteredAfterACopyWithoutOneRaisesOnlyTheTickedLines()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: null);
        (await household.CopyAsync(household.Groceries, household.Service)).EnsureSuccessStatusCode();
        int next = household.Year + 1;

        HttpResponseMessage response = await household.Client.AddFigureAsync("inflation-rate", "4.5", $"{next}-01-01");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Toast().ShouldContain(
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

        HttpResponseMessage corrected = await household.Client.CorrectFigureAsync(id, "4.5", $"{next}-01-01");
        IReadOnlyList<decimal> afterCorrection = (await household.LineAsync(next, "Groceries")).Months;
        HttpResponseMessage removed = await household.Client.RemoveFigureAsync(id);
        IReadOnlyList<decimal> afterRemoval = (await household.LineAsync(next, "Groceries")).Months;

        corrected.Toast().ShouldContain(
            $"Inflation rate corrected: 4.50% from 1 January {next}. 1 line in the {next} budget changed, R 360 less for the year.");
        afterCorrection.ShouldAllBe(amount => amount == 6270m);
        removed.Toast().ShouldContain(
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
        HttpResponseMessage response = await client.CorrectFigureAsync(id, "4.5", $"{next}-01-01");

        response.Toast().ShouldContain(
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

        HttpResponseMessage response = await household.Client.AddFigureAsync(kind, "9", $"{next}-{from}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Toast().ShouldNotContain("budget");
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
        string version = await household.Client.FigureVersionAsync(id);

        HttpResponseMessage corrected = await SettingsInTests.WhileABudgetChangesAsync(household.Services, next, () => household.Client.CorrectFigureAsync(id, "4.5", $"{next}-01-01", version));
        HttpResponseMessage removed = await SettingsInTests.WhileABudgetChangesAsync(household.Services, next, () => household.Client.RemoveFigureAsync(id));

        const string Message = "Someone else changed the budget at the same time. Nothing was saved. Try again.";
        corrected.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        IHtmlDocument form = await corrected.DocumentAsync();
        form.Body!.TextContent.ShouldContain(Message);
        form.ByTestId("global-variable-percent").GetAttribute("value").ShouldBe("4.5");
        removed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await removed.DocumentAsync()).ByTestId("global-variable-problem").TextContent.Trim().ShouldBe(Message);
        (await FiguresAsync(household)).ShouldBe([5m]);
        (await household.LineAsync(next, "Groceries")).Months.ShouldAllBe(amount => amount == 6300m);

        (await household.Client.CorrectFigureAsync(id, "4.5", $"{next}-01-01", version)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await household.LineAsync(next, "Groceries")).Months.ShouldAllBe(amount => amount == 6270m);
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
}
