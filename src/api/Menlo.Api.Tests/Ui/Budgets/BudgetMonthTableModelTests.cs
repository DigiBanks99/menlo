using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// How a month's read becomes the table the page shows, and how the page's address carries the open month.
/// </summary>
public sealed class BudgetMonthTableModelTests
{
    private static readonly DateOnly July2026 = new(2026, 7, 1);

    [Test]
    [Arguments("3", 3)]
    [Arguments("12", 12)]
    [Arguments("0", null)]
    [Arguments("13", null)]
    [Arguments("-1", null)]
    [Arguments("March", null)]
    [Arguments(null, null)]
    public void TheQueryReadsAMonthFromOneToTwelveOnly(string? month, int? expected) =>
        BudgetQuery.From("2026", null, null, 2026, month).Month.ShouldBe(expected);

    [Test]
    public void TheMonthIsInTheAddressAndTogglesOffWhenItIsTheOpenOne()
    {
        BudgetQuery query = new(2026, "proposals");

        query.ToggleMonth(3).ShouldBe("/budgets?year=2026&month=3&panel=proposals");
        (query with { Month = 3 }).ToggleMonth(3).ShouldBe("/budgets?year=2026&panel=proposals");
        (query with { Month = 3 }).ToggleMonth(4).ShouldBe("/budgets?year=2026&month=4&panel=proposals");
        new BudgetQuery(2026).Url().ShouldBe("/budgets?year=2026");
    }

    [Test]
    public void TheMonthStripLinksEachMonthAndMarksTheOpenOne()
    {
        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026, Month: 2), exists: true, July2026);

        model.Months.Select(m => m.Url).ShouldBe([.. Enumerable.Range(1, 12).Select(m => m == 2 ? "/budgets?year=2026" : $"/budgets?year=2026&month={m}")]);
        model.Months.Select(m => m.Expanded).ShouldBe([.. Enumerable.Range(1, 12).Select(m => m == 2 ? "true" : "false")]);
        model.YearTile.Url.ShouldBeNull();
        model.MonthTable.ShouldBeNull();
    }

    [Test]
    public void ATableShowsEachLinesFiguresBandAndText()
    {
        Guid home = Guid.NewGuid();
        MonthTableDto dto = new(
            2026,
            3,
            BudgetMonthState.Frozen,
            [
                new MonthLineTypeDto(
                    LineType.Fixed,
                    [
                        Line("Rates", home, planned: 800m, actual: 1070m, standIn: false, VarianceBand.Worse, "R270 over to date"),
                        Line("Levy", home, planned: 900m, actual: null, standIn: false, VarianceBand.NotKnown, null)
                    ]),
                new MonthLineTypeDto(LineType.Provision, [Line("Service", home, planned: 100m, actual: 100m, standIn: true, VarianceBand.NotKnown, null)])
            ],
            [
                new MonthCategoryDto(home, "Home", null, LineDirection.Expense, 1800m, 1170m, -630m, 1800m, 1170m, 500m, VarianceBand.NotKnown, "R500 unsorted"),
                new MonthCategoryDto(Guid.NewGuid(), "Water", home, LineDirection.Expense, 100m, 100m, 0m, 100m, 100m, null, VarianceBand.OnPlan, null)
            ],
            new MonthNetDto(-1800m, -1170m, 630m, -1800m, -1170m, VarianceBand.Better));

        BudgetMonthTableModel model = BudgetMonthTableModel.For(dto, "/budgets?year=2026");

        model.Title.ShouldBe("March 2026");
        model.State.ShouldBe("frozen");
        model.StateLabel.ShouldBe("Frozen");
        model.CloseUrl.ShouldBe("/budgets?year=2026");
        model.Groups.Select(g => g.Label).ShouldBe(["Fixed", "Provisions"]);

        BudgetMonthTableRow rates = model.Groups[0].Rows[0];
        rates.ShouldSatisfyAllConditions(
            r => r.Planned.ShouldBe("R\u00a0800.00"),
            r => r.Actual!.Text.ShouldBe("R\u00a01\u00a0070.00"),
            r => r.Variance.ShouldBe("R\u00a0270.00"),
            r => r.Band.ShouldBe("worse"),
            r => r.BandLabel.ShouldBe("Worse than planned"),
            r => r.Text.ShouldBe("R270 over to date"));

        model.Groups[0].Rows[1].Actual.ShouldBeNull();
        model.Groups[0].Rows[1].Variance.ShouldBeNull();
        model.Groups[1].Rows[0].Actual!.IsStandIn.ShouldBeTrue();
        model.Categories.Select(c => (c.Name, c.Level)).ShouldBe([("Home", 0), ("Water", 1)]);
        model.Categories[0].Text.ShouldBe("R500 unsorted");
        model.Net.ShouldSatisfyAllConditions(
            n => n.Name.ShouldBe("Net"),
            n => n.Band.ShouldBe("better"),
            n => n.Planned.ShouldBe("−R\u00a01\u00a0800.00"));
    }

    [Test]
    [Arguments(BudgetMonthState.Current, "current", "This month")]
    [Arguments(BudgetMonthState.Ahead, "ahead", "Ahead")]
    public void ATableNamesTheMonthsState(BudgetMonthState state, string css, string label)
    {
        MonthTableDto dto = new(
            2026, 9, state, [], [], new MonthNetDto(0m, 0m, 0m, 0m, 0m, VarianceBand.NotKnown));

        BudgetMonthTableModel model = BudgetMonthTableModel.For(dto, "/budgets?year=2026");

        model.ShouldSatisfyAllConditions(
            m => m.State.ShouldBe(css),
            m => m.StateLabel.ShouldBe(label),
            m => m.Title.ShouldBe("September 2026"),
            m => m.HasLines.ShouldBeFalse());
    }

    private static MonthLineDto Line(string name, Guid category, decimal planned, decimal? actual, bool standIn, VarianceBand band, string? text) =>
        new(Guid.NewGuid(), name, category, LineDirection.Expense, planned, actual, standIn, actual - planned, planned, actual ?? 0m, band, text);
}
