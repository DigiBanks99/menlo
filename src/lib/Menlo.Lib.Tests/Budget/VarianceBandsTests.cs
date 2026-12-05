using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Shouldly;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The bands an actual falls in against its plan.
/// </summary>
public sealed class VarianceBandsTests
{
    [Test]
    [Arguments(1000, 1050, VarianceBand.OnPlan)]
    [Arguments(1000, 950, VarianceBand.OnPlan)]
    [Arguments(1000, 1051, VarianceBand.Worse)]
    [Arguments(1000, 949, VarianceBand.Better)]
    [Arguments(2000, 2100, VarianceBand.OnPlan)]
    [Arguments(2000, 2101, VarianceBand.Worse)]
    [Arguments(100, 150, VarianceBand.OnPlan)]
    [Arguments(100, 151, VarianceBand.Worse)]
    [Arguments(0, 50, VarianceBand.OnPlan)]
    public void AnExpenseIsOnPlanWithin5PercentOrR50WhicheverIsLarger(decimal planned, decimal actual, VarianceBand expected) =>
        VarianceBands.Judge(LineDirection.Expense, planned, actual).ShouldBe(expected);

    [Test]
    [Arguments(1000, 1201, VarianceBand.Worse)]
    [Arguments(5000, 6000, VarianceBand.Worse)]
    [Arguments(5000, 6001, VarianceBand.WellWorse)]
    [Arguments(5000, 5499, VarianceBand.Worse)]
    [Arguments(1000, 1500, VarianceBand.WellWorse)]
    [Arguments(1000, 1499, VarianceBand.Worse)]
    [Arguments(1000, 1700, VarianceBand.WellWorse)]
    [Arguments(0, 500, VarianceBand.WellWorse)]
    [Arguments(0, 200, VarianceBand.Worse)]
    public void AnExpenseIsWellWorseOnlyWhenMoreThan20PercentAndAtLeastR500Over(decimal planned, decimal actual, VarianceBand expected) =>
        VarianceBands.Judge(LineDirection.Expense, planned, actual).ShouldBe(expected);

    [Test]
    public void IncomeFlipsTheDirection()
    {
        VarianceBands.Judge(LineDirection.Income, 10000, 10400).ShouldBe(VarianceBand.OnPlan);
        VarianceBands.Judge(LineDirection.Income, 10000, 11000).ShouldBe(VarianceBand.Better);
        VarianceBands.Judge(LineDirection.Income, 10000, 9000).ShouldBe(VarianceBand.Worse);
        VarianceBands.Judge(LineDirection.Income, 10000, 7000).ShouldBe(VarianceBand.WellWorse);
        VarianceBands.Judge(LineDirection.Expense, 10000, 7000).ShouldBe(VarianceBand.Better);
    }

    [Test]
    public void TheCurrentMonthShowsAnExpenseAlreadyOverItsPlan()
    {
        VarianceBands.JudgeCurrentMonth(LineDirection.Expense, 1000, 1320).ShouldBe(VarianceBand.Worse);
        VarianceBands.JudgeCurrentMonth(LineDirection.Expense, 1000, 1800).ShouldBe(VarianceBand.WellWorse);
        VarianceBands.JudgeCurrentMonth(LineDirection.Expense, 1000, 600).ShouldBe(VarianceBand.NotKnown);
        VarianceBands.JudgeCurrentMonth(LineDirection.Expense, 1000, 1020).ShouldBe(VarianceBand.NotKnown);
    }

    [Test]
    public void TheCurrentMonthShowsIncomeThatHasMetItsPlan()
    {
        VarianceBands.JudgeCurrentMonth(LineDirection.Income, 10000, 10000).ShouldBe(VarianceBand.OnPlan);
        VarianceBands.JudgeCurrentMonth(LineDirection.Income, 10000, 12000).ShouldBe(VarianceBand.OnPlan);
        VarianceBands.JudgeCurrentMonth(LineDirection.Income, 10000, 9900).ShouldBe(VarianceBand.NotKnown);
    }
}
