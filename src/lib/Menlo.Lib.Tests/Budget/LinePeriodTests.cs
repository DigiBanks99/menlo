using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// A line over a period: the month table's figures for one line, month by month.
/// </summary>
public sealed class LinePeriodTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateOnly June = new(2027, 6, 1);

    [Test]
    public void EachMonthCarriesTheSameFiguresAndBandAsTheMonthTable()
    {
        (BudgetAggregate budget, Line rates) = SetUp();
        Actuals actuals = Actuals.From([Spend(1, rates, 1000), Spend(2, rates, 1270), Spend(3, rates, 1000)]);

        LinePeriod period = LinePeriod.Read(budget, rates.Id, 1, 4, June, actuals)!;

        period.Months.Select(m => m.Month).ShouldBe([1, 2, 3, 4]);
        foreach (LinePeriodMonth month in period.Months)
        {
            MonthTableLine row = MonthTable.Build(2027, month.Month, June, budget.Categories, budget.Lines, actuals)
                .Lines.Single(l => l.LineId == rates.Id);
            month.Planned.ShouldBe(row.Planned);
            month.Actual.ShouldBe(row.Actual);
            month.Variance.ShouldBe(row.Variance);
            month.Band.ShouldBe(row.Band);
        }

        period.Months[1].Planned.ShouldBe(1000m);
        period.Months[1].Actual.ShouldBe(1270m);
        period.Months[1].Variance.ShouldBe(270m);
        period.Months[1].Band.ShouldBe(VarianceBand.Worse);
    }

    [Test]
    public void AMonthAheadIsPlannedWithNoBand()
    {
        (BudgetAggregate budget, Line rates) = SetUp();

        LinePeriod period = LinePeriod.Read(budget, rates.Id, 6, 8, June, Actuals.None)!;

        period.Months.Select(m => m.State).ShouldBe([BudgetMonthState.Current, BudgetMonthState.Ahead, BudgetMonthState.Ahead]);
        period.Months[2].Planned.ShouldBe(1000m);
        period.Months[2].Band.ShouldBe(VarianceBand.NotKnown);
    }

    [Test]
    public void AnUnknownLineOrBadMonthsReadNothing()
    {
        (BudgetAggregate budget, Line rates) = SetUp();

        LinePeriod.Read(budget, LineId.NewId(), 1, 3, June, Actuals.None).ShouldBeNull();
        LinePeriod.Read(budget, rates.Id, 0, 3, June, Actuals.None).ShouldBeNull();
        LinePeriod.Read(budget, rates.Id, 4, 3, June, Actuals.None).ShouldBeNull();
        LinePeriod.Read(budget, rates.Id, 1, 13, June, Actuals.None).ShouldBeNull();
    }

    private static ActualSplit Spend(int month, Line line, decimal amount) =>
        new(PaymentKind.ExpensePayment, month, line.Id, null, amount);

    private static (BudgetAggregate Budget, Line Rates) SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = budget.AddLine(
            new NewLine(home.Id, "Rates", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household, false),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(1, [new LineAmount(rates.Id, Money.Create(1000, "ZAR").Value)], January);
        return (budget, rates);
    }
}
