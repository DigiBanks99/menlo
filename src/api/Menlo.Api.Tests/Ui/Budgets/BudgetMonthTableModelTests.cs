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
    public void ATableShowsTheCategoryTreeWithEachRowsFiguresBandAndText()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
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
                new MonthLineTypeDto(LineType.Provision, [Line("Service", water, planned: 100m, actual: 100m, standIn: true, VarianceBand.NotKnown, null)])
            ],
            [
                new MonthCategoryDto(home, "Home", null, LineDirection.Expense, 1800m, 1170m, -630m, 1800m, 1170m, 500m, VarianceBand.Better, "R500 unsorted"),
                new MonthCategoryDto(water, "Water", home, LineDirection.Expense, 100m, 100m, 0m, 100m, 100m, null, VarianceBand.OnPlan, null)
            ],
            new MonthNetDto(-1800m, -1170m, 630m, -1800m, -1170m, VarianceBand.Better));
        BudgetLineRow[] homeLines = [LineRow(dto.LineTypes[0].Lines[0], "Fixed", "Yearly change"), LineRow(dto.LineTypes[0].Lines[1], "Fixed", null)];
        BudgetCategoryRow[] tree =
        [
            CategoryRow(home, "Home", "top", homeLines, open: true, hasChildren: true) with
            {
                Unsorted = [null, null, "R 500.00", .. new string?[9]],
                UnsortedAmounts = [null, null, 500m, .. new decimal?[9]]
            },
            CategoryRow(water, "Water", "child", [LineRow(dto.LineTypes[1].Lines[0], "Provision", null)], open: false, hasChildren: false)
        ];

        BudgetMonthTableModel model = BudgetMonthTableModel.For(dto, "/budgets?year=2026", tree);

        model.Title.ShouldBe("March 2026");
        model.State.ShouldBe("frozen");
        model.StateLabel.ShouldBe("Frozen");
        model.CloseUrl.ShouldBe("/budgets?year=2026");
        model.ColumnClass.ShouldBe("month-table__col month-table__col--frozen");
        model.Rows.Select(r => (r.Kind, r.Name)).ShouldBe(
            [
                ("section", "Income"), ("section-total", "Income total"),
                ("section", "Expenses"), ("top", "Home"), ("line", "Rates"), ("line", "Levy"), ("unsorted", "Unsorted"), ("child", "Water"), ("section-total", "Expenses total")
            ]);

        // A category adds up everything under it: its lines, its subcategory and what is unsorted on it
        BudgetMonthTableRow home1 = model.Rows[3];
        home1.ShouldSatisfyAllConditions(
            r => r.Planned.ShouldBe("R 1 800.00"),
            r => r.Actual!.Text.ShouldBe("R 1 670.00"),
            r => r.Variance.ShouldBe("−R 130.00"),
            r => r.YearToDatePlanned.ShouldBe("R 1 800.00"),
            r => r.YearToDateActual.ShouldBe("R 1 670.00"),
            r => r.Tone.ShouldBe("info"),
            r => r.Open.ShouldBeTrue(),
            r => r.TypeLabel.ShouldBeNull(),
            r => r.Judgement.ShouldBeNull());

        BudgetMonthTableRow rates = model.Rows[4];
        rates.ShouldSatisfyAllConditions(
            r => r.Planned.ShouldBe("R 800.00"),
            r => r.Actual!.Text.ShouldBe("R 1 070.00"),
            r => r.Variance.ShouldBe("+R 270.00"),
            r => r.Band.BandLabel.ShouldBe("Worse than planned"),
            r => r.Tone.ShouldBe("warning"),
            r => r.TypeLabel.ShouldBe("Fixed"),
            r => r.Note.ShouldBe("Yearly change"),
            r => r.Judgement.ShouldBe("R\u00a0270.00 over to date"),
            r => r.HasText.ShouldBeTrue());

        model.Rows[5].Actual.ShouldBeNull();
        model.Rows[5].Variance.ShouldBeNull();
        model.Rows[5].Judgement.ShouldBe("Not known yet");
        model.Rows[6].Actual!.Text.ShouldBe("R 500.00");
        model.Rows[7].Actual!.IsStandIn.ShouldBeTrue();
        model.Rows[7].Variance.ShouldBeNull();
        model.Rows[1].Planned.ShouldBe("R 0.00");
        model.Rows[8].ShouldSatisfyAllConditions(
            r => r.Planned.ShouldBe(home1.Planned),
            r => r.Actual!.Text.ShouldBe(home1.Actual!.Text));
        model.Net.ShouldSatisfyAllConditions(
            n => n.Name.ShouldBe("Net"),
            n => n.Band.Band.ShouldBe("better"),
            n => n.Planned.ShouldBe("−R 1 800.00"),
            n => n.Variance.ShouldBe("+R 130.00"));
    }

    [Test]
    public void AMonthWhoseActualIsOnlyThePlanStandingInShowsNoVarianceOrJudgement()
    {
        Guid home = Guid.NewGuid();
        MonthTableDto dto = new(
            2026,
            9,
            BudgetMonthState.Ahead,
            [new MonthLineTypeDto(LineType.Fixed, [Line("Rates", home, planned: 800m, actual: 800m, standIn: true, VarianceBand.NotKnown, null)])],
            [new MonthCategoryDto(home, "Home", null, LineDirection.Expense, 800m, 800m, 0m, 800m, 800m, null, VarianceBand.NotKnown, null)],
            new MonthNetDto(-800m, -800m, 0m, -800m, -800m, VarianceBand.NotKnown));
        BudgetLineRow[] homeLines = [LineRow(dto.LineTypes[0].Lines[0], "Fixed", null)];

        BudgetMonthTableModel model = BudgetMonthTableModel.For(dto, "/budgets?year=2026", [CategoryRow(home, "Home", "top", homeLines, open: true, hasChildren: false)]);

        model.Rows.Where(row => row.Name is "Home" or "Rates" or "Expenses total")
            .ShouldAllBe(row => row.Actual!.IsStandIn && row.Variance == null && row.Judgement == null);
        model.Net.Actual!.IsStandIn.ShouldBeTrue();
        model.Net.Variance.ShouldBeNull();
    }

    [Test]
    public void ACategoryThatIsFoldedHidesItsSubcategoriesAndLines()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        MonthTableDto dto = new(
            2026,
            3,
            BudgetMonthState.Frozen,
            [new MonthLineTypeDto(LineType.Fixed, [Line("Rates", water, planned: 800m, actual: 800m, standIn: false, VarianceBand.OnPlan, null)])],
            [
                new MonthCategoryDto(home, "Home", null, LineDirection.Expense, 800m, 800m, 0m, 800m, 800m, null, VarianceBand.OnPlan, null),
                new MonthCategoryDto(water, "Water", home, LineDirection.Expense, 800m, 800m, 0m, 800m, 800m, null, VarianceBand.OnPlan, null)
            ],
            new MonthNetDto(-800m, -800m, 0m, -800m, -800m, VarianceBand.OnPlan));
        BudgetCategoryRow[] tree =
        [
            CategoryRow(home, "Home", "top", [], open: false, hasChildren: true),
            CategoryRow(water, "Water", "child", [LineRow(dto.LineTypes[0].Lines[0], "Fixed", null)], open: true, hasChildren: false) with { Shown = false }
        ];

        BudgetMonthTableModel model = BudgetMonthTableModel.For(dto, "/budgets?year=2026", tree);

        model.Rows.Select(r => r.Name).ShouldBe(["Income", "Income total", "Expenses", "Home", "Expenses total"]);
        model.Rows[3].Foldable.ShouldBeTrue();
        model.Rows[3].OpenText.ShouldBe("false");
        model.Rows[3].Planned.ShouldBe("R 800.00"); // folded, it still adds up what is under it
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
            m => m.HasRows.ShouldBeFalse());
    }


    private static BudgetLineRow LineRow(MonthLineDto line, string type, string? note) =>
        new(line.Id, line.Name, "top", "expense", null, [], string.Empty, [], [], TypeLabel: type, Note: note);

    private static BudgetCategoryRow CategoryRow(Guid id, string name, string level, IReadOnlyList<BudgetLineRow> lines, bool open, bool hasChildren) =>
        new(id, name, level, null, null, string.Empty, string.Empty, lines, HasChildren: hasChildren, Open: open, Shown: true, ToggleUrl: $"/budgets?year=2026&open={id}");
    private static MonthLineDto Line(string name, Guid category, decimal planned, decimal? actual, bool standIn, VarianceBand band, string? text) =>
        new(Guid.NewGuid(), name, category, LineDirection.Expense, planned, actual, standIn, actual - planned, planned, actual ?? 0m, band, text);
}
