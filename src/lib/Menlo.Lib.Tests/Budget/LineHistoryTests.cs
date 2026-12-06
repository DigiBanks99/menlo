using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// A line's year as its history reads it: twelve months of planned amounts beside what was recorded, never the plan
/// standing in.
/// </summary>
public sealed class LineHistoryTests
{
    private static readonly UserId Wilma = UserId.NewId();

    [Test]
    public void ALineYearHasTwelveMonthsOfItsPlan()
    {
        (BudgetAggregate budget, Line water) = BudgetWithWater(1000m);

        LineYear year = LineYear.Of(budget.Year, water, Actuals.None);

        year.ShouldSatisfyAllConditions(
            y => y.Year.ShouldBe(2026),
            y => y.LineId.ShouldBe(water.Id),
            y => y.Name.ShouldBe("Water"),
            y => y.Months.Select(m => m.Month).ShouldBe(Enumerable.Range(1, 12)),
            y => y.Months.ShouldAllBe(m => m.Planned == Rand(1000m)));
    }

    [Test]
    public void ARecordedMonthShowsWhatWasRecordedAndAnEmptyOneShowsNothingNotThePlan()
    {
        (BudgetAggregate budget, Line water) = BudgetWithWater(1000m);
        Actuals actuals = Actuals.From(
        [
            Spend(PaymentKind.ExpensePayment, 3, water, 1200m),
            Spend(PaymentKind.Refund, 3, water, 200m),
            Spend(PaymentKind.ExpensePayment, 5, water, 0m)
        ]);

        LineYear year = LineYear.Of(budget.Year, water, actuals);

        year.Months[2].Actual.ShouldBe(Rand(1000m));
        year.Months[4].Actual.ShouldBe(Rand(0m));
        year.Months[0].Actual.ShouldBeNull();
        year.Months[5].Actual.ShouldBeNull();
    }

    [Test]
    public void AHistoryListsTheLineFirstAndTheYearsBeforeIt()
    {
        (BudgetAggregate budget, Line water) = BudgetWithWater(1000m);
        LineYear year = LineYear.Of(budget.Year, water, Actuals.None);
        LineYear earlier = year with { Year = 2025 };

        LineHistory history = new([year, earlier]);

        history.PreviousYears.ShouldBe([earlier]);
        new LineHistory([year]).PreviousYears.ShouldBeEmpty();
    }

    private static (BudgetAggregate Budget, Line Water) BudgetWithWater(decimal amount)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2026).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(1, [new LineAmount(water.Id, Rand(amount))], new DateOnly(2026, 1, 1));
        return (budget, water);
    }

    private static ActualSplit Spend(PaymentKind kind, int month, Line line, decimal amount) => new(kind, month, line.Id, null, amount);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
}
