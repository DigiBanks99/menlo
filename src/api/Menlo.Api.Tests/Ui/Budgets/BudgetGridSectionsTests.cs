using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// How the grid is split into Income and Expenses, and how each row adds up what is under it.
/// </summary>
public sealed class BudgetGridSectionsTests
{
    private static readonly DateOnly July2026 = new(2026, 7, 1);

    private static string Money(decimal amount) => MoneyFormat.Rand(amount);

    private static decimal[] Year(decimal amount) => [.. Enumerable.Repeat(amount, 12)];

    private static PlanLineDto Line(string name, LineDirection direction, decimal monthly) =>
        new(Guid.NewGuid(), name, direction, Year(monthly), monthly * 12);

    [Test]
    public void TheGridHasAnIncomeSectionThenAnExpensesSectionEachWithItsTotalAndTheNetIsTheDifference()
    {
        Guid home = Guid.NewGuid();
        Guid salary = Guid.NewGuid();
        CategoryDto[] categories = [new(home, "Home", null, []), new(salary, "Salary", null, [])];
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, true, [Line("Bond", LineDirection.Expense, 3000m)]),
            new(salary, "Salary", null, true, [Line("Pay", LineDirection.Income, 8000m)])
        ]);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, categories, plan: plan);

        ItShouldHaveTheIncomeSectionFirstThenExpenses();
        ItShouldPutEachCategoryInTheSectionOfItsLinesDirection();
        ItShouldTotalEachSectionInEveryMonthAndTheYear();
        ItShouldMakeTheNetTheIncomeTotalLessTheExpensesTotal();

        void ItShouldHaveTheIncomeSectionFirstThenExpenses() => model.GridSections
            .Select(section => (section.Key, section.Heading, section.TotalLabel))
            .ShouldBe([("income", "Income", "Income total"), ("expense", "Expenses", "Expenses total")]);

        void ItShouldPutEachCategoryInTheSectionOfItsLinesDirection()
        {
            model.GridSections[0].Rows.Select(row => row.Name).ShouldBe(["Salary"]);
            model.GridSections[1].Rows.Select(row => row.Name).ShouldBe(["Home"]);
        }

        void ItShouldTotalEachSectionInEveryMonthAndTheYear()
        {
            model.GridSections[0].Total.Planned.ShouldAllBe(amount => amount == 8000m);
            model.GridSections[1].Total.Planned.ShouldAllBe(amount => amount == 3000m);
            model.GridSections[0].Total.PlannedYearText.ShouldBe(Money(96000m));
            model.GridSections[1].Total.PlannedYearText.ShouldBe(Money(36000m));
        }

        void ItShouldMakeTheNetTheIncomeTotalLessTheExpensesTotal()
        {
            model.NetRow.Take(12).ShouldAllBe(tile => tile.Net == Money(5000m));
            model.NetRow[12].Net.ShouldBe(Money(60000m));
        }
    }

    [Test]
    public void ACategoryWithLinesOfBothDirectionsIsInBothSectionsUnderTheSameNameWithoutNetting()
    {
        Guid home = Guid.NewGuid();
        CategoryDto[] categories = [new(home, "Home", null, [])];
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, true, [Line("Rent received", LineDirection.Income, 2000m), Line("Bond", LineDirection.Expense, 3000m)])
        ]);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, categories, plan: plan);

        model.GridSections[0].Rows.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            row => row.Name.ShouldBe("Home"),
            row => row.Lines.Select(line => line.Name).ShouldBe(["Rent received"]),
            row => row.PlannedIn(0).ShouldBe(Money(2000m)));
        model.GridSections[1].Rows.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            row => row.Name.ShouldBe("Home"),
            row => row.Lines.Select(line => line.Name).ShouldBe(["Bond"]),
            row => row.PlannedIn(0).ShouldBe(Money(3000m)));
    }

    [Test]
    public void ACategoryRowAddsUpWhatIsUnderItInEveryMonthAndTheYearFoldedOrOpen()
    {
        Guid home = Guid.NewGuid();
        Guid water = Guid.NewGuid();
        Guid rates = Guid.NewGuid();
        CategoryDto[] categories = [new(home, "Home", null, [new(water, "Water", home, []), new(rates, "Rates", home, [])])];
        decimal[] fromMarch = [0, 0, 2200, 2200, 2200, 2200, 2200, 2200, 2200, 2200, 2200, 2200];
        PlanDto plan = new(2026,
        [
            new(home, "Home", null, false, []),
            new(water, "Water", home, true, [new(Guid.NewGuid(), "Municipal", LineDirection.Expense, fromMarch, fromMarch.Sum())]),
            new(rates, "Rates", home, true, [Line("Levy", LineDirection.Expense, 800m), Line("Refuse", LineDirection.Expense, 100m)])
        ]);

        foreach (BudgetQuery query in new[] { new BudgetQuery(2026), new BudgetQuery(2026, Open: BudgetQuery.AllOpen) })
        {
            BudgetPageModel model = BudgetPageModel.Create(query, exists: true, July2026, categories, plan: plan);
            BudgetCategoryRow[] rows = [.. model.GridSections[1].Rows];
            BudgetCategoryRow top = rows.Single(row => row.Level == "top");
            BudgetCategoryRow[] children = [.. rows.Where(row => row.Level == "child")];

            for (int month = 0; month < 12; month++)
            {
                top.Rollup!.Planned[month].ShouldBe(children.Sum(child => child.Rollup!.Planned[month]));
            }

            top.Rollup!.PlannedYear.ShouldBe(children.Sum(child => child.Rollup!.PlannedYear));
            top.PlannedIn(0).ShouldBe(Money(900m));
            top.PlannedIn(2).ShouldBe(Money(3100m));
            top.Rollup.PlannedYearText.ShouldBe(Money((900m * 12) + (2200m * 10)));
            model.GridSections[1].Total.PlannedYear.ShouldBe(top.Rollup.PlannedYear);
        }
    }

    [Test]
    public void AMembersViewRollsUpTheMembersShareOfEachLine()
    {
        Guid home = Guid.NewGuid();
        Guid member = Guid.NewGuid();
        CategoryDto[] categories = [new(home, "Home", null, [])];
        PlanLineDto bond = Line("Bond", LineDirection.Expense, 3000m);
        PlanDto plan = new(2026, [new(home, "Home", null, true, [bond])]);
        BudgetViewDto personal = new(
            2026,
            member,
            [],
            [new ViewLineDto(bond.Id, bond.Name, home, "Expense", Year(1500m), [.. Year(1500m).Select(amount => (decimal?)amount)])],
            new ViewTotalsDto(Year(0m), Year(0m), Year(1500m), Year(1500m), Year(-1500m), Year(-1500m)),
            null,
            []);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026, View: member.ToString(), Open: BudgetQuery.AllOpen), exists: true, July2026, categories, plan: plan, view: personal);

        BudgetCategoryRow category = model.GridSections[1].Rows.ShouldHaveSingleItem();
        category.PlannedIn(0).ShouldBe(Money(1500m));
        model.GridSections[1].Total.PlannedYearText.ShouldBe(Money(18000m));
    }

    [Test]
    public void OnlyANetPayLineCountsInTheIncomeAndItsPayslipsOtherLinesNeverDo()
    {
        Guid payslips = Guid.NewGuid();
        CategoryDto[] categories = [new(payslips, "Payslips", null, [])];
        PlanLineDto net = Line("Main job net pay", LineDirection.Income, 35500m);
        PlanLineDto gross = Line("Salary", LineDirection.Income, 50000m);
        PlanLineDto tax = Line("PAYE", LineDirection.Expense, 8500m);
        PlanDto plan = new(2026, [new(payslips, "Payslips", null, true, [net, gross, tax])]);
        Guid payslipId = Guid.NewGuid();
        BudgetViewDto household = new(
            2026,
            null,
            [
                new ViewPayslipDto(
                    payslipId,
                    Guid.NewGuid(),
                    "Main job",
                    [
                        new ViewPayslipLineDto(new ViewLineDto(gross.Id, gross.Name, payslips, "Income", Year(50000m), Year(50000m).Select(amount => (decimal?)amount).ToArray()), "Earning", false),
                        new ViewPayslipLineDto(new ViewLineDto(tax.Id, tax.Name, payslips, "Expense", Year(8500m), Year(8500m).Select(amount => (decimal?)amount).ToArray()), "Tax", false),
                        new ViewPayslipLineDto(new ViewLineDto(net.Id, net.Name, payslips, "Income", Year(35500m), Year(35500m).Select(amount => (decimal?)amount).ToArray()), null, true)
                    ],
                    Year(50000m),
                    Year(35500m))
            ],
            [],
            new ViewTotalsDto(Year(35500m), Year(35500m), Year(0m), Year(0m), Year(35500m), Year(35500m)),
            null,
            []);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026, Open: BudgetQuery.AllOpen), exists: true, July2026, categories, plan: plan, household: household);

        BudgetCategoryRow category = model.GridSections[0].Rows.ShouldHaveSingleItem();
        category.Lines.ShouldBeEmpty();
        category.PayslipRows.ShouldHaveSingleItem().Name.ShouldBe("Main job");
        category.PlannedIn(0).ShouldBe(Money(35500m));
        model.GridSections[0].Total.PlannedYearText.ShouldBe(Money(426000m));
        model.GridSections[1].Total.PlannedYear.ShouldBe(0m);
        model.Months.ShouldAllBe(tile => tile.Net == Money(35500m));
        model.YearTile.Net.ShouldBe(Money(426000m));
        model.NetRow[12].Net.ShouldBe(Money(426000m));
    }

    [Test]
    public void APayslipSitsInTheCategoryItsEarningsAreInAndNowhereElse()
    {
        Guid salaris = Guid.NewGuid();
        Guid payslips = Guid.NewGuid();
        CategoryDto[] categories = [new(salaris, "Pay", null, []), new(payslips, "Payslips", null, [])];
        PlanLineDto earning = Line("Basic", LineDirection.Income, 50000m);
        PlanLineDto net = Line("Main job net pay", LineDirection.Income, 35500m);
        PlanDto plan = new(2026,
        [
            new(salaris, "Pay", null, true, [earning]),
            new(payslips, "Payslips", null, true, [net])
        ]);
        BudgetViewDto household = new(
            2026,
            null,
            [
                new ViewPayslipDto(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    "Main job",
                    [
                        new ViewPayslipLineDto(new ViewLineDto(earning.Id, earning.Name, salaris, "Income", Year(50000m), Year(50000m).Select(amount => (decimal?)amount).ToArray()), "Earning", false),
                        new ViewPayslipLineDto(new ViewLineDto(net.Id, net.Name, payslips, "Income", Year(35500m), Year(35500m).Select(amount => (decimal?)amount).ToArray()), null, true)
                    ],
                    Year(50000m),
                    Year(35500m))
            ],
            [],
            new ViewTotalsDto(Year(35500m), Year(35500m), Year(0m), Year(0m), Year(35500m), Year(35500m)),
            null,
            []);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026, Open: BudgetQuery.AllOpen), exists: true, July2026, categories, plan: plan, household: household);

        ItShouldPutTheEarningsCategoryInIncomeHoldingThePayslipRolledUpToNetPay();
        ItShouldShowThePayslipOnce();
        ItShouldNotPutAnEmptyCategoryInExpensesBecauseOfTheDefault();
        ItShouldLeaveTheNetUnchanged();

        void ItShouldPutTheEarningsCategoryInIncomeHoldingThePayslipRolledUpToNetPay()
        {
            BudgetCategoryRow row = model.GridSections[0].Rows.Single(r => r.Name == "Pay");
            row.PayslipRows.ShouldHaveSingleItem().Name.ShouldBe("Main job");
            row.PlannedIn(0).ShouldBe(Money(35500m));
            model.GridSections[1].Rows.ShouldNotContain(r => r.Name == "Pay");
        }

        void ItShouldShowThePayslipOnce() =>
            model.GridSections.SelectMany(section => section.Rows).Sum(row => row.PayslipRows.Count).ShouldBe(1);

        void ItShouldNotPutAnEmptyCategoryInExpensesBecauseOfTheDefault() =>
            model.GridSections[1].Rows.ShouldBeEmpty();

        void ItShouldLeaveTheNetUnchanged()
        {
            model.GridSections[0].Total.PlannedYearText.ShouldBe(Money(426000m));
            model.Months.ShouldAllBe(tile => tile.Net == Money(35500m));
            model.NetRow[12].Net.ShouldBe(Money(426000m));
        }
    }

    [Test]
    public void AnEmptyCategoryFollowsItsGroupAndAnEmptyPayslipCategoryIsIncome()
    {
        Guid pay = Guid.NewGuid();
        Guid bonus = Guid.NewGuid();
        Guid extra = Guid.NewGuid();
        Guid payslips = Guid.NewGuid();
        CategoryDto[] categories =
        [
            new(pay, "Pay", null, [new(bonus, "Bonus", pay, []), new(extra, "Extra", pay, [])]),
            new(payslips, "Payslips", null, [])
        ];
        PlanDto plan = new(2026,
        [
            new(pay, "Pay", null, false, []),
            new(bonus, "Bonus", pay, true, [Line("Bonus", LineDirection.Income, 1000m)]),
            new(extra, "Extra", pay, true, []),
            new(payslips, "Payslips", null, true, [])
        ]);

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026, Open: BudgetQuery.AllOpen), exists: true, July2026, categories, plan: plan);

        model.GridSections[0].Rows.Select(row => row.Name).ShouldBe(["Pay", "Bonus", "Extra", "Payslips"]);
        model.GridSections[1].Rows.ShouldBeEmpty();
    }

    [Test]
    public void ACategoryWithNothingInItIsAnExpenseCategory()
    {
        Guid home = Guid.NewGuid();
        CategoryDto[] categories = [new(home, "Home", null, [])];

        BudgetPageModel model = BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026, categories);

        model.GridSections[0].Rows.ShouldBeEmpty();
        model.GridSections[1].Rows.Select(row => row.Name).ShouldBe(["Home"]);
    }

    [Test]
    public void AYearWithNoCategoriesHasNoSections() =>
        BudgetPageModel.Create(new BudgetQuery(2026), exists: true, July2026).GridSections.ShouldBeEmpty();
}
