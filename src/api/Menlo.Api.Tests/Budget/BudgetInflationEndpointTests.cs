using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Lib.Budget.Entities;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// Year copy raises the lines that follow inflation, through the JSON API, against a real PostgreSQL database.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(GlobalVariablesInTests.Key)]
public sealed class BudgetInflationEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheChecklistListsTheLinesThatCanFollowWithWhatTheyGoUpTo()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await household.FollowAsync(household.Groceries);

        CopyChecklistDto checklist = await household.ChecklistAsync();

        checklist.Inflation.ShouldBe(5m);
        checklist.InflationLines.Select(l => (l.Id, l.Name, l.CategoryName, l.IsEventLine, l.Follows, l.Amount, l.RaisedAmount)).ShouldBe(
        [
            (household.Service, "Car service", "Car", true, false, 6500m, 6825m),
            (household.Insurance, "Insurance", "Car", false, false, 1272m, 1335.60m),
            (household.Groceries, "Groceries", "Food", false, true, 6000m, 6300m)
        ]);
        checklist.InflationLines.Single(l => l.Id == household.Insurance).YearlyChanges.ShouldBe([new CopyYearlyChangeDto(7, 6m, null)]);
    }

    [Test]
    public async Task WithoutAFigureForThe1stOfJanuaryTheChecklistHasNoRaisedAmounts()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: null);
        await GlobalVariablesInTests.AddInflationAsync(household.Services, 5m, new DateOnly(household.Year + 1, 1, 2));

        CopyChecklistDto checklist = await household.ChecklistAsync();

        checklist.Inflation.ShouldBeNull();
        checklist.InflationLines.Count.ShouldBe(3);
        checklist.InflationLines.ShouldAllBe(l => l.RaisedAmount == null);
    }

    [Test]
    public async Task TheFigureThatCountsOnThe1stOfJanuaryIsUsed()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await GlobalVariablesInTests.AddInflationAsync(household.Services, 4m, new DateOnly(household.Year + 1, 1, 1));
        await GlobalVariablesInTests.AddInflationAsync(household.Services, 9m, new DateOnly(household.Year + 1, 1, 2));

        (await household.ChecklistAsync()).Inflation.ShouldBe(4m);
    }

    [Test]
    public async Task ACopyWithoutInflationLinesUsesEachLinesOwnChoiceAndCopiesTheRestAsBefore()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await household.FollowAsync(household.Groceries);

        (await household.CopyAsync()).StatusCode.ShouldBe(HttpStatusCode.Created);

        PlanLineDto groceries = await household.LineAsync(household.Year + 1, "Groceries");
        groceries.Months.ShouldAllBe(amount => amount == 6300m);
        PlanLineDto insurance = await household.LineAsync(household.Year + 1, "Insurance");
        insurance.Months.ShouldBe([1272m, 1272m, 1272m, 1272m, 1272m, 1272m, 1348.32m, 1348.32m, 1348.32m, 1348.32m, 1348.32m, 1348.32m]);
        insurance.YearlyChanges.ShouldNotBeNull().ShouldHaveSingleItem().Percent.ShouldBe(6m);
        PlanLineDto service = await household.LineAsync(household.Year + 1, "Car service");
        service.Total.ShouldBe(6500m);
    }

    [Test]
    public async Task TheLinesGivenFollowAndEveryOtherLineStops()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await household.FollowAsync(household.Groceries);

        (await household.CopyAsync(household.Service, household.Insurance)).StatusCode.ShouldBe(HttpStatusCode.Created);

        (await household.LineAsync(household.Year + 1, "Groceries")).Months.ShouldAllBe(amount => amount == 6000m);
        PlanLineDto insurance = await household.LineAsync(household.Year + 1, "Insurance");
        insurance.Months.ShouldAllBe(amount => amount == 1335.60m);
        insurance.YearlyChanges.ShouldNotBeNull().ShouldBeEmpty();
        PlanLineDto service = await household.LineAsync(household.Year + 1, "Car service");
        service.Months.ShouldBe([0m, 0m, 4200m, 0m, 0m, 0m, 0m, 0m, 2625m, 0m, 0m, 0m]);
        (await household.ChecklistAsync()).InflationLines.Where(l => l.Follows).Select(l => l.Name).ShouldBe(["Car service", "Insurance"]);
        (await household.ChecklistAsync(household.Year + 1)).InflationLines.Where(l => l.Follows).Select(l => l.Name).ShouldBe(["Car service", "Insurance"]);
        (await household.LineAsync(household.Year, "Insurance")).YearlyChanges.ShouldNotBeNull().ShouldHaveSingleItem();
    }

    [Test]
    public async Task ASecondCopyAYearLaterHasTheSameLinesTickedAndStartsFromTheRaisedAmounts()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m, years: 3);
        (await household.CopyAsync(household.Groceries)).StatusCode.ShouldBe(HttpStatusCode.Created);

        CopyInflationLineDto groceries = (await household.ChecklistAsync(household.Year + 1)).InflationLines.Single(l => l.Name == "Groceries");
        groceries.ShouldSatisfyAllConditions(
            l => l.Follows.ShouldBeTrue(),
            l => l.Amount.ShouldBe(6300m),
            l => l.RaisedAmount.ShouldBe(6615m));

        (await household.Client.PostAsync($"/api/budgets/{household.Year + 1}/copy", null, Cancellation)).StatusCode.ShouldBe(HttpStatusCode.Created);

        (await household.LineAsync(household.Year + 2, "Groceries")).Months.ShouldAllBe(amount => amount == 6615m);
    }

    [Test]
    public async Task ALineThatCannotFollowIsRefusedAndNothingIsCopied()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        LineDto tithe = await household.AddLineAsync(household.Food, "Tithe", LineType.Fixed);
        (await household.Client.PatchAsJsonAsync(
            $"/api/budgets/{household.Year}/lines/{tithe.Id}",
            new { percentage = new { rate = 10m, baseLineId = household.Groceries } },
            Cancellation)).EnsureSuccessStatusCode();

        HttpResponseMessage refused = await household.CopyAsync(household.Groceries, tithe.Id);
        HttpResponseMessage unknown = await household.CopyAsync(Guid.NewGuid());

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync(Cancellation)).ShouldContain("Budget.LineCannotFollowInflation");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await household.Client.GetAsync($"/api/budgets/{household.Year + 1}", Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await household.ChecklistAsync()).InflationLines.ShouldAllBe(l => !l.Follows && l.Name != "Tithe");
    }

    [Test]
    public async Task AYearlyChangeStopsTheLineFollowing()
    {
        await using InflationHousehold household = await InflationHousehold.StartAsync(fixture, inflation: 5m);
        await household.FollowAsync(household.Groceries);

        (await household.Client.PostAsJsonAsync(
            $"/api/budgets/{household.Year}/lines/{household.Groceries}/yearly-changes",
            new YearlyChangeRequest(7, 10m, null),
            Cancellation)).EnsureSuccessStatusCode();

        (await household.ChecklistAsync()).InflationLines.ShouldAllBe(l => !l.Follows);
    }
}
