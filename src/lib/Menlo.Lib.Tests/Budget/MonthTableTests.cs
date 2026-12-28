using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// A month laid out as a table: each line judged by its type, then the categories and the net on their totals.
/// </summary>
public sealed class MonthTableTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void LinesAreGroupedAsFixedVariableProvisionThenEvent()
    {
        Home home = SetUp();

        MonthTable table = Build(home, 3, June, Actuals.None);

        table.Lines.Select(l => l.LineType)
            .ShouldBe([LineType.Fixed, LineType.Fixed, LineType.Variable, LineType.Provision, LineType.Event]);
        table.Lines.Select(l => l.Name).ShouldBe(["Rates", "Salary", "Food", "Insurance", "Trip"]);
    }

    [Test]
    public void ACompletedMonthShowsTheLinesPlanActualVarianceAndYearToDate()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Rates, 1000), Spend(2, home.Rates, 1270), Spend(3, home.Rates, 1000)]);

        MonthTableLine rates = Line(Build(home, 3, June, actuals), home.Rates);

        rates.Planned.ShouldBe(1000m);
        rates.Actual.ShouldBe(1000m);
        rates.IsStandIn.ShouldBeFalse();
        rates.Variance.ShouldBe(0m);
        rates.YearToDatePlanned.ShouldBe(3000m);
        rates.YearToDateActual.ShouldBe(3270m);
        rates.Band.ShouldBe(VarianceBand.Worse);
        rates.Text.ShouldBe("R270 over to date");
    }

    [Test]
    public void AFixedLineIsJudgedOnItsVarianceYearToDateThroughTheMonthViewed()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Rates, 1000), Spend(2, home.Rates, 1270), Spend(3, home.Rates, 2000)]);

        MonthTableLine february = Line(Build(home, 2, June, actuals), home.Rates);
        MonthTableLine march = Line(Build(home, 3, June, actuals), home.Rates);

        february.Text.ShouldBe("R270 over to date");
        february.Band.ShouldBe(VarianceBand.Worse);
        march.Text.ShouldBe("R1 270 over to date");
        march.Band.ShouldBe(VarianceBand.WellWorse);
    }

    [Test]
    public void AStandInIsShownButNotJudged()
    {
        Home home = SetUp();

        MonthTableLine rates = Line(Build(home, 3, June, Actuals.None), home.Rates);

        rates.Actual.ShouldBe(1000m);
        rates.IsStandIn.ShouldBeTrue();
        rates.Band.ShouldBe(VarianceBand.NotKnown);
        rates.Text.ShouldBeNull();
    }

    [Test]
    public void AVariableLineIsJudgedOnItsLastThreeRecordedMonths()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Food, 2500), Spend(2, home.Food, 2500), Spend(3, home.Food, 3250)]);

        MonthTableLine food = Line(Build(home, 3, June, actuals), home.Food);

        food.Text.ShouldBe("R750 over, last 3 months");
        food.Band.ShouldBe(VarianceBand.Worse);
    }

    [Test]
    public void AProvisionSaysHowMuchIsUsedAndLeftAndOnlyJudgesWhenOver()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(1, home.Insurance, 3600)]);

        MonthTableLine insurance = Line(Build(home, 2, June, actuals), home.Insurance);

        insurance.Text.ShouldBe("30% used, R8 400 left");
        insurance.Band.ShouldBe(VarianceBand.OnPlan);
    }

    [Test]
    public void AnEventLineIsJudgedYearToDateSoALateEventNetsOutOnceTheEarlierMonthIsCaptured()
    {
        Home home = SetUp();
        DateOnly august = new(2027, 8, 1);
        Actuals paidLate = Actuals.From([Spend(6, home.Trip, 1000)]);
        Actuals captured = Actuals.From([Spend(5, home.Trip, 0), Spend(6, home.Trip, 1000)]);

        MonthTableLine counted = Line(Build(home, 6, august, paidLate), home.Trip);
        MonthTableLine nettedOut = Line(Build(home, 6, august, captured), home.Trip);

        counted.Band.ShouldBe(VarianceBand.WellWorse);
        counted.Text.ShouldBe("R1 000 over for the year");
        nettedOut.Band.ShouldBe(VarianceBand.OnPlan);
        nettedOut.Text.ShouldBeNull();
    }

    [Test]
    public void ACapturedZeroIsRecordedSoItIsJudgedAndDoesNotStandIn()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Rates, 0)]);

        MonthTableLine rates = Line(Build(home, 3, June, actuals), home.Rates);

        rates.Actual.ShouldBe(0m);
        rates.IsStandIn.ShouldBeFalse();
        rates.Band.ShouldBe(VarianceBand.Better);
        rates.Text.ShouldBe("R1 000 under to date");
    }

    [Test]
    public void LinesUnderAnUnsortedSplitAreNotJudgedAndTheCategoryShowsWhatIsUnsorted()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Rates, 5000), Unsorted(3, home.Category, 500)]);

        MonthTable table = Build(home, 3, June, actuals);

        MonthTableLine rates = Line(table, home.Rates);
        MonthTableLine food = Line(table, home.Food);
        MonthTableCategory category = table.Categories.Single(c => c.CategoryId == home.Category.Id);

        rates.Band.ShouldBe(VarianceBand.NotKnown);
        rates.Text.ShouldBeNull();
        food.Actual.ShouldBeNull();
        food.IsStandIn.ShouldBeFalse();
        category.Unsorted.ShouldBe(500m);
        category.Text.ShouldBe("R500 unsorted");
    }

    [Test]
    public void UnsortedIncomeRaisesItsCategoryAndTheNetInTheMonthAndToDate()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([UnsortedIncome(3, home.Pay, 24000)]);

        MonthTable march = Build(home, 3, June, actuals);
        MonthTable april = Build(home, 4, June, actuals);
        decimal expenses = march.Categories.Single(c => c.Name == "Household").Actual;

        MonthTableCategory pay = march.Categories.Single(c => c.CategoryId == home.Pay.Id);
        pay.ShouldSatisfyAllConditions(
            c => c.Direction.ShouldBe(LineDirection.Income),
            c => c.Actual.ShouldBe(24000m),
            c => c.Variance.ShouldBe(-1000m),
            c => c.YearToDateActual.ShouldBe(74000m),
            c => c.Band.ShouldBe(VarianceBand.OnPlan),
            c => c.Unsorted.ShouldBe(24000m),
            c => c.UnsortedIncome.ShouldBe(24000m),
            c => c.Text.ShouldBe("R24 000 unsorted"));
        Line(march, home.Salary).ShouldSatisfyAllConditions(
            l => l.Actual.ShouldBeNull(),
            l => l.Band.ShouldBe(VarianceBand.NotKnown));
        march.Net.Actual.ShouldBe(24000m - expenses);
        march.Net.YearToDateActual.ShouldBe(74000m - (3 * expenses));
        april.Categories.Single(c => c.CategoryId == home.Pay.Id).YearToDateActual.ShouldBe(99000m);
    }

    [Test]
    public void ACategoryWithBothKindsUnsortedCountsEachByItsKindOnce()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([UnsortedIncome(3, home.Pay, 24000), Unsorted(3, home.Pay, 500)]);

        MonthTableCategory pay = Build(home, 3, June, actuals).Categories.Single(c => c.CategoryId == home.Pay.Id);

        pay.Actual.ShouldBe(23500m);
        pay.Unsorted.ShouldBe(24500m);
        pay.UnsortedIncome.ShouldBe(24000m);
    }

    [Test]
    public void ACategoryIsColouredOnItsTotalAgainstItsTotalPlanWithNoTextOfItsOwn()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Rates, 500), Spend(3, home.Food, 2000)]);

        MonthTableCategory category = Build(home, 3, June, actuals).Categories.Single(c => c.CategoryId == home.Category.Id);

        category.Direction.ShouldBe(LineDirection.Expense);
        category.Planned.ShouldBe(4500m);
        category.Actual.ShouldBe(3500m);
        category.Variance.ShouldBe(-1000m);
        category.Band.ShouldBe(VarianceBand.Better);
        category.Text.ShouldBeNull();
    }

    [Test]
    public void ATopLevelCategoryAddsUpItsSubcategories()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Rates, 1000), Spend(3, home.Food, 2000)]);

        MonthTable table = Build(home, 3, June, actuals);

        table.Categories.Select(c => c.Name).ShouldBe(["Household", "Pantry", "Pay"]);
        table.Categories[0].ParentId.ShouldBeNull();
        table.Categories[1].ParentId.ShouldBe(table.Categories[0].CategoryId);
        table.Categories[0].Planned.ShouldBe(table.Categories[1].Planned);
        table.Categories[0].Actual.ShouldBe(table.Categories[1].Actual);
        table.Categories[2].Direction.ShouldBe(LineDirection.Income);
    }

    [Test]
    public void TheNetIsIncomeLessExpensesAndIsJudgedWithHigherBetter()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Salary, 30000), Spend(3, home.Rates, 1000)]);

        MonthTableNet net = Build(home, 3, June, actuals).Net;

        // Food, insurance and the trip stand in at their plans
        net.Planned.ShouldBe(25000m - 1000m - 2500m - 1000m);
        net.Actual.ShouldBe(30000m - 1000m - 2500m - 1000m);
        net.Band.ShouldBe(VarianceBand.Better);
    }

    [Test]
    public void TheCurrentMonthIsGreyForTheNetAndShowsOnlyAnExpenseAlreadyOver()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(6, home.Rates, 1320), Spend(6, home.Food, 100)]);

        MonthTable table = Build(home, 6, June, actuals);

        MonthTableLine rates = Line(table, home.Rates);
        MonthTableLine food = Line(table, home.Food);
        rates.Band.ShouldBe(VarianceBand.Worse);
        rates.Text.ShouldBe("R320 over this month");
        food.Band.ShouldBe(VarianceBand.NotKnown);
        table.Net.Band.ShouldBe(VarianceBand.NotKnown);
        table.State.ShouldBe(BudgetMonthState.Current);
    }

    [Test]
    public void AMonthAheadIsNotJudgedAnywhere()
    {
        Home home = SetUp();

        MonthTable table = Build(home, 9, June, Actuals.From([Spend(1, home.Rates, 9000)]));

        table.State.ShouldBe(BudgetMonthState.Ahead);
        table.Lines.ShouldAllBe(l => l.Band == VarianceBand.NotKnown && l.Text == null);
        table.Categories.ShouldAllBe(c => c.Band == VarianceBand.NotKnown);
        table.Net.Band.ShouldBe(VarianceBand.NotKnown);
    }

    // ---- previewing proposals

    [Test]
    public void APreviewChangingALineFromMarchPlansItsNewAmountAndKeepsTheStoredOne()
    {
        Home home = SetUp();
        PlanPreview preview = PreviewOf(RaisedFromMarch(home.Rates, 1200));

        MonthTable table = Build(home, 3, January, Actuals.None, preview);

        MonthTableLine rates = Line(table, home.Rates);
        rates.Planned.ShouldBe(1200m);
        rates.StoredPlanned.ShouldBe(1000m);
        rates.YearToDatePlanned.ShouldBe(3200m);
        rates.StoredYearToDatePlanned.ShouldBe(3000m);
        rates.ProposalId.ShouldBeNull();
        Line(table, home.Food).StoredPlanned.ShouldBeNull();
        Line(table, home.Food).StoredYearToDatePlanned.ShouldBeNull();
    }

    [Test]
    public void APreviewedLineFollowsThePreviewInItsVarianceCategoryAndNet()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Rates, 1000)]);
        PlanPreview preview = PreviewOf(RaisedFromMarch(home.Rates, 1200));

        MonthTable plain = Build(home, 3, June, actuals);
        MonthTable table = Build(home, 3, January, actuals, preview);

        // The actual is what was paid; the plan it is judged against is the previewed one
        MonthTableLine rates = Line(table, home.Rates);
        rates.Actual.ShouldBe(1000m);
        rates.Variance.ShouldBe(-200m);

        MonthTableCategory pantry = table.Categories.Single(c => c.CategoryId == home.Category.Id);
        pantry.Planned.ShouldBe(plain.Categories.Single(c => c.CategoryId == home.Category.Id).Planned + 200m);
        pantry.StoredPlanned.ShouldBe(plain.Categories.Single(c => c.CategoryId == home.Category.Id).Planned);
        pantry.StoredYearToDatePlanned.ShouldNotBeNull();

        table.Net.Planned.ShouldBe(plain.Net.Planned - 200m);
        table.Net.StoredPlanned.ShouldBe(plain.Net.Planned);
        table.Net.YearToDatePlanned.ShouldBe(plain.Net.YearToDatePlanned - 200m);
        table.Net.StoredYearToDatePlanned.ShouldBe(plain.Net.YearToDatePlanned);

        // A category no proposal touches has nothing stored beside it
        table.Categories.Single(c => c.CategoryId == home.Salary.CategoryId).StoredPlanned.ShouldBeNull();
    }

    [Test]
    public void AStandInFollowsThePreviewedPlan()
    {
        Home home = SetUp();
        PlanPreview preview = PreviewOf(RaisedFromMarch(home.Rates, 1200));

        MonthTableLine rates = Line(Build(home, 3, January, Actuals.None, preview), home.Rates);

        rates.IsStandIn.ShouldBeTrue();
        rates.Actual.ShouldBe(1200m);
        rates.StoredPlanned.ShouldBe(1000m);
    }

    [Test]
    public void AFrozenMonthWithAPreviewEqualsTheMonthWithoutOne()
    {
        Home home = SetUp();
        Actuals actuals = Actuals.From([Spend(3, home.Rates, 1100)]);
        PlanPreview preview = PreviewOf(RaisedFromMarch(home.Rates, 1200, openFrom: 7));

        MonthTable plain = Build(home, 3, June, actuals);
        MonthTable previewed = Build(home, 3, June, actuals, preview);

        previewed.Lines.ShouldBe(plain.Lines);
        previewed.Categories.ShouldBe(plain.Categories);
        previewed.Net.ShouldBe(plain.Net);
    }

    [Test]
    public void YearToDatePlannedInALaterMonthIncludesThePreviewedMonths()
    {
        Home home = SetUp();
        PlanPreview preview = PreviewOf(RaisedFromMarch(home.Rates, 1200));

        MonthTableLine rates = Line(Build(home, 5, January, Actuals.None, preview), home.Rates);

        rates.Planned.ShouldBe(1200m);
        rates.YearToDatePlanned.ShouldBe(1000m + 1000m + 1200m + 1200m + 1200m);
        rates.StoredYearToDatePlanned.ShouldBe(5000m);
    }

    [Test]
    public void ANewLineAProposalStagesIsInItsCategoryWithNoActualAndWithoutThePreviewItIsAbsent()
    {
        Home home = SetUp();
        ProposalId proposal = ProposalId.NewId();
        LineId gymId = LineId.NewId();
        PreviewedLine gym = new(gymId, proposal, home.Category.Id, "Gym", LineDirection.Expense, LineType.Fixed, MonthsFrom(3, 450m, 0m, 0m));

        MonthTable table = Build(home, 3, January, Actuals.None, PreviewOf(gym));

        MonthTableLine line = Line(table, gymId);
        line.CategoryId.ShouldBe(home.Category.Id);
        line.Planned.ShouldBe(450m);
        line.Actual.ShouldBeNull();
        line.Variance.ShouldBeNull();
        line.Band.ShouldBe(VarianceBand.NotKnown);
        line.Text.ShouldBeNull();
        line.ProposalId.ShouldBe(proposal);
        line.StoredPlanned.ShouldBeNull();

        MonthTable plain = Build(home, 3, January, Actuals.None);
        plain.Lines.ShouldNotContain(l => l.LineId == gymId);
        table.Categories.Single(c => c.CategoryId == home.Category.Id).Planned
            .ShouldBe(plain.Categories.Single(c => c.CategoryId == home.Category.Id).Planned + 450m);
    }

    [Test]
    public void WithoutAPreviewNothingHasAStoredFigure()
    {
        Home home = SetUp();

        MonthTable table = Build(home, 3, January, Actuals.None);

        table.Lines.ShouldAllBe(l => l.StoredPlanned == null && l.StoredYearToDatePlanned == null && l.ProposalId == null);
        table.Categories.ShouldAllBe(c => c.StoredPlanned == null && c.StoredYearToDatePlanned == null);
        table.Net.StoredPlanned.ShouldBeNull();
        table.Net.StoredYearToDatePlanned.ShouldBeNull();
    }

    private static PlanPreview PreviewOf(params PreviewedLine[] lines) => new([], lines);

    // A line planning the amount from March on, or from another month when the preview only opens later
    private static PreviewedLine RaisedFromMarch(Line line, decimal amount, int openFrom = 3) =>
        new(line.Id, null, line.CategoryId, line.Name, line.Direction, line.LineType, MonthsFrom(openFrom, amount, 1000m, 1000m));

    private static IReadOnlyList<PreviewedMonth> MonthsFrom(int from, decimal amount, decimal stored, decimal before) =>
    [
        .. Enumerable.Range(1, 12).Select(month => new PreviewedMonth(
            month,
            Rand(month >= from ? amount : before),
            Rand(stored),
            null,
            [],
            month >= from))
    ];

    private static MonthTableLine Line(MonthTable table, Line line) => Line(table, line.Id);

    private static MonthTableLine Line(MonthTable table, LineId id) => table.Lines.Single(l => l.LineId == id);

    private static ActualSplit Spend(int month, Line line, decimal amount) =>
        new(PaymentKind.ExpensePayment, month, line.Id, null, amount);

    private static ActualSplit Unsorted(int month, Category category, decimal amount) =>
        new(PaymentKind.ExpensePayment, month, null, category.Id, amount);

    private static ActualSplit UnsortedIncome(int month, Category category, decimal amount) =>
        new(PaymentKind.IncomePayment, month, null, category.Id, amount);

    private static MonthTable Build(Home home, int month, DateOnly currentMonth, Actuals actuals, PlanPreview? preview = null) =>
        MonthTable.Build(2027, month, currentMonth, home.Budget.Categories, home.Budget.Lines, actuals, preview);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static Home SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category household = budget.AddCategory("Household", null).Value;
        Category pantry = budget.AddCategory("Pantry", household.Id).Value;
        Category pay = budget.AddCategory("Pay", null).Value;

        Line Add(Category category, string name, LineDirection direction, LineType type) => budget.AddLine(
            new NewLine(category.Id, name, direction, type, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;

        Line rates = Add(pantry, "Rates", LineDirection.Expense, LineType.Fixed);
        Line food = Add(pantry, "Food", LineDirection.Expense, LineType.Variable);
        Line insurance = Add(pantry, "Insurance", LineDirection.Expense, LineType.Provision);
        Line trip = Add(pantry, "Trip", LineDirection.Expense, LineType.Event);
        Line salary = Add(pay, "Salary", LineDirection.Income, LineType.Fixed);

        budget.Commit(
            1,
            [
                new LineAmount(rates.Id, Rand(1000)),
                new LineAmount(food.Id, Rand(2500)),
                new LineAmount(insurance.Id, Rand(1000)),
                new LineAmount(salary.Id, Rand(25000))
            ],
            January);
        budget.SetEventAmount(trip.Id, 5, Rand(1000), January);

        return new Home(budget, pantry, rates, food, insurance, trip, salary);
    }

    private sealed record Home(
        BudgetAggregate Budget,
        Category Category,
        Line Rates,
        Line Food,
        Line Insurance,
        Line Trip,
        Line Salary)
    {
        public Category Pay => Budget.Categories.Single(c => c.Id == Salary.CategoryId);
    }
}
