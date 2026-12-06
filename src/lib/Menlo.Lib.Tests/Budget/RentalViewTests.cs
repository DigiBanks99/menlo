using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// A rental unit's view, with the current month pinned to May.
/// </summary>
public sealed class RentalViewTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly HashSet<UserId> Members = [Wilma];
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat, Cottage };

    [Test]
    public void RentalProfitIsTheUtilityRecoveryLessThirtyPercentOfASharedLine()
    {
        (BudgetAggregate budget, Line water, Line recovery) = NewBudget();

        RentalView view = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027);

        ItShouldTakeAllOfTheRecovery();
        ItShouldTakeThirtyPercentOfTheSharedLine();
        ItShouldSubtractOneFromTheOther();
        ItShouldListBothLines();

        void ItShouldTakeAllOfTheRecovery() => view.Months[7].IncomePlanned.ShouldBe(1_500m);

        void ItShouldTakeThirtyPercentOfTheSharedLine() => view.Months[7].ExpensesPlanned.ShouldBe(900m);

        void ItShouldSubtractOneFromTheOther() => view.Months[7].ProfitPlanned.ShouldBe(600m);

        void ItShouldListBothLines() => view.Lines.Select(l => l.LineId).ShouldBe([recovery.Id, water.Id], ignoreOrder: true);
    }

    [Test]
    public void ASharedLineCountsOnlyFromTheMonthTheShareStarts()
    {
        (BudgetAggregate budget, _, _) = NewBudget();

        RentalView view = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027);

        view.Months[4].ExpensesPlanned.ShouldBe(0m);
        view.Months[5].ExpensesPlanned.ShouldBe(900m);
    }

    [Test]
    public void AnotherUnitsShareAndRecoveryAreNotInThisUnitsView()
    {
        (BudgetAggregate budget, _, _) = NewBudget();

        RentalView view = RentalView.Of(2027, Cottage, budget.Lines, Actuals.None, May2027);

        view.ShouldSatisfyAllConditions(
            v => v.Lines.ShouldBeEmpty(),
            v => v.Months.ShouldAllBe(m => m.ProfitPlanned == 0m && m.ProfitActual == 0m));
    }

    [Test]
    public void ALineWithNothingRecordedStandsInItsPlan()
    {
        (BudgetAggregate budget, _, _) = NewBudget();

        RentalView view = RentalView.Of(2027, Flat, budget.Lines, Actuals.None, May2027);

        view.Months[7].ProfitActual.ShouldBe(600m);
    }

    [Test]
    public void RecordedActualsReplaceThePlanAndTheShareAppliesToThem()
    {
        (BudgetAggregate budget, Line water, Line recovery) = NewBudget();
        Actuals actuals = Actuals.From(
        [
            new ActualSplit(PaymentKind.ExpensePayment, 7, water.Id, null, 4_000m),
            new ActualSplit(PaymentKind.IncomePayment, 7, recovery.Id, null, 1_200m)
        ]);

        RentalView view = RentalView.Of(2027, Flat, budget.Lines, actuals, May2027);

        view.Months[6].ShouldSatisfyAllConditions(
            m => m.IncomeActual.ShouldBe(1_200m),
            m => m.ExpensesActual.ShouldBe(1_200m),
            m => m.ProfitActual.ShouldBe(0m),
            m => m.Variance.ShouldBe(-600m));
    }

    [Test]
    public void AnUnsortedSplitOnTheCategoryTurnsTheStandInOff()
    {
        (BudgetAggregate budget, Line water, _) = NewBudget();
        Actuals actuals = Actuals.From([new ActualSplit(PaymentKind.ExpensePayment, 7, null, water.CategoryId, 300m)]);

        RentalView view = RentalView.Of(2027, Flat, budget.Lines, actuals, May2027);

        view.Lines.Single(l => l.LineId == water.Id).Actual[6].ShouldBeNull();
    }

    [Test]
    public void AMonthIsJudgedLikeANetOnceItIsOverAndGreyBefore()
    {
        (BudgetAggregate budget, Line water, Line recovery) = NewBudget();
        Actuals actuals = Actuals.From(
        [
            new ActualSplit(PaymentKind.ExpensePayment, 2, water.Id, null, 0m),
            new ActualSplit(PaymentKind.IncomePayment, 2, recovery.Id, null, 1_500m),
            new ActualSplit(PaymentKind.IncomePayment, 3, recovery.Id, null, 500m),
            new ActualSplit(PaymentKind.IncomePayment, 5, recovery.Id, null, 500m)
        ]);
        DateOnly june = new(2027, 6, 1);

        RentalView view = RentalView.Of(2027, Flat, budget.Lines, actuals, june);

        ItShouldBeOnPlanWhenTheActualMeetsThePlan();
        ItShouldBeWellWorseWhenProfitIsMuchLower();
        ItShouldBeGreyWhereNothingIsRecorded();
        ItShouldBeGreyWhileTheMonthIsOpen();

        void ItShouldBeOnPlanWhenTheActualMeetsThePlan() => view.Months[1].Band.ShouldBe(VarianceBand.OnPlan);

        void ItShouldBeWellWorseWhenProfitIsMuchLower() => view.Months[2].Band.ShouldBe(VarianceBand.WellWorse);

        void ItShouldBeGreyWhereNothingIsRecorded() => view.Months[3].Band.ShouldBe(VarianceBand.NotKnown);

        void ItShouldBeGreyWhileTheMonthIsOpen() => view.Months[5].Band.ShouldBe(VarianceBand.NotKnown);
    }

    private static (BudgetAggregate Budget, Line Water, Line Recovery) NewBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line water = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>(),
            Units).Value;
        Line recovery = budget.AddLine(
            new NewLine(home.Id, "Utility recovery", LineDirection.Income, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household, RentalUnitId: Flat),
            Members,
            new HashSet<BeneficiaryTagId>(),
            Units).Value;
        budget.Commit(1, [Amount(water, 3_000), Amount(recovery, 1_500)], January2027);
        budget.SetRentalShare(water.Id, Flat, 6, 30m, January2027, Units);

        return (budget, water, recovery);
    }

    private static LineAmount Amount(Line line, decimal amount) => new(line.Id, Money.Create(amount, "ZAR").Value);
}
