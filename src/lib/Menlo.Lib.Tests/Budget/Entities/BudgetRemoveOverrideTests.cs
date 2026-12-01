using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Removing the override on one month of a budget line, with the current month pinned.
/// </summary>
public sealed class BudgetRemoveOverrideTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void RemovingAnOverrideRestoresTheCalculatedAmount()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.Override(water.Id, 7, Rand(1800), May2027);
        budget.ClearDomainEvents();

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 7, May2027);

        ItShouldPlanTheCalculatedAmountInJulyAgain();
        ItShouldAnswerWithTheRestoredMonth();
        ItShouldKeepNoOverride();
        ItShouldAnnounceIt();

        void ItShouldPlanTheCalculatedAmountInJulyAgain() => Planned(water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldAnswerWithTheRestoredMonth() => result.Value.ShouldSatisfyAllConditions(
            p => p.Month.ShouldBe(7),
            p => p.Amount.Amount.ShouldBe(1000m),
            p => p.CalculatedAmount.Amount.ShouldBe(1000m));

        void ItShouldKeepNoOverride() => water.Overrides.ShouldBeEmpty();

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBeOfType<LineOverrideRemovedEvent>()
            .ShouldSatisfyAllConditions(
                e => e.BudgetId.ShouldBe(budget.Id),
                e => e.LineId.ShouldBe(water.Id),
                e => e.Month.ShouldBe(7));
    }

    [Test]
    public void RemovingAnOverrideAfterALaterCommitRestoresTheNewCalculation()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.Override(water.Id, 9, Rand(50), May2027);
        budget.Commit(6, [Amount(water, 1200)], May2027);

        budget.RemoveOverride(water.Id, 9, May2027);

        ItShouldPlanTheLaterBaselineInSeptember();

        void ItShouldPlanTheLaterBaselineInSeptember() => Month(water, 9).ShouldSatisfyAllConditions(
            p => p.Amount.Amount.ShouldBe(1200m),
            p => p.CalculatedAmount.Amount.ShouldBe(1200m));
    }

    [Test]
    public void RemovingOneMonthsOverrideLeavesTheOthers()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.Override(water.Id, 6, Rand(600), May2027);
        budget.Override(water.Id, 8, Rand(800), May2027);

        budget.RemoveOverride(water.Id, 6, May2027);

        ItShouldKeepAugustsOverride();
        ItShouldStillPlanIt();

        void ItShouldKeepAugustsOverride() => water.Overrides.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(o => o.Month.ShouldBe(8), o => o.Amount.Amount.ShouldBe(800m));

        void ItShouldStillPlanIt() => Planned(water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 800m, 1000m, 1000m, 1000m, 1000m]);
    }

    [Test]
    public void RemovingTheOnlyAmountALineHasRestoresR0()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Override(water.Id, 6, Rand(300), May2027);

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 6, May2027);

        ItShouldPlanNothingInJune();

        void ItShouldPlanNothingInJune() => result.Value.Amount.Amount.ShouldBe(0m);
    }

    [Test]
    public void TheCurrentMonthsOverrideCanBeRemoved()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 400)], May2027);
        budget.Override(water.Id, 5, Rand(10), May2027);

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 5, May2027);

        ItShouldBeRemoved();

        void ItShouldBeRemoved() => result.ShouldSatisfyAllConditions(
            r => r.Value.Amount.Amount.ShouldBe(400m),
            _ => water.Overrides.ShouldBeEmpty());
    }

    [Test]
    public void AMonthCanBeOverriddenAgainOnceItsOverrideIsRemoved()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.Override(water.Id, 7, Rand(1800), May2027);
        budget.RemoveOverride(water.Id, 7, May2027);

        budget.Override(water.Id, 7, Rand(900), May2027);

        ItShouldPlanTheNewOverride();

        void ItShouldPlanTheNewOverride() => Month(water, 7).ShouldSatisfyAllConditions(
            p => p.Amount.Amount.ShouldBe(900m),
            p => p.CalculatedAmount.Amount.ShouldBe(1000m));
    }

    [Test]
    public void AFrozenMonthsOverrideCantBeRemovedAndNothingChanges()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        DateOnly march = new(2027, 3, 1);
        budget.Commit(3, [Amount(water, 100)], march);
        budget.Override(water.Id, 3, Rand(250), march);
        budget.ClearDomainEvents();

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 3, May2027);

        ItShouldBeRefused();
        ItShouldKeepTheOverrideAndWhatMarchPlans();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<OverrideMonthFrozenError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.OverrideMonthFrozen"),
            e => e.Month.ShouldBe(3));

        void ItShouldKeepTheOverrideAndWhatMarchPlans() => budget.ShouldSatisfyAllConditions(
            _ => water.Overrides.ShouldHaveSingleItem().Month.ShouldBe(3),
            _ => Month(water, 3).Amount.Amount.ShouldBe(250m),
            _ => Month(water, 3).CalculatedAmount.Amount.ShouldBe(100m),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void AFrozenMonthIsRefusedEvenWhenItHasNoOverride()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 4, May2027);

        ItShouldSayTheMonthIsFrozen();

        void ItShouldSayTheMonthIsFrozen() => result.Error.ShouldBeOfType<OverrideMonthFrozenError>();
    }

    [Test]
    public void AMonthWithoutAnOverrideIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.Override(water.Id, 8, Rand(800), May2027);
        budget.ClearDomainEvents();

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 7, May2027);

        ItShouldSayThereIsNoOverride();
        ItShouldChangeNothing();

        void ItShouldSayThereIsNoOverride() => result.Error.ShouldBeOfType<OverrideNotFoundError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.OverrideNotFound"),
            e => e.LineId.ShouldBe(water.Id),
            e => e.Month.ShouldBe(7));

        void ItShouldChangeNothing() => budget.ShouldSatisfyAllConditions(
            _ => water.Overrides.ShouldHaveSingleItem().Month.ShouldBe(8),
            _ => Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 800m, 1000m, 1000m, 1000m, 1000m]),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void RemovingTheSameOverrideTwiceIsRefusedTheSecondTime()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Override(water.Id, 6, Rand(300), May2027);
        budget.RemoveOverride(water.Id, 6, May2027);

        Result<PlannedAmount, BudgetError> again = budget.RemoveOverride(water.Id, 6, May2027);

        ItShouldSayThereIsNoOverride();

        void ItShouldSayThereIsNoOverride() => again.Error.ShouldBeOfType<OverrideNotFoundError>();
    }

    [Test]
    public void AnOverrideOnAnotherLineIsNotRemoved()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        Line rates = AddLine(budget, "Rates");
        budget.Override(rates.Id, 6, Rand(300), May2027);

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 6, May2027);

        ItShouldBeRefusedForWater();
        ItShouldKeepRatesOverride();

        void ItShouldBeRefusedForWater() => result.Error.ShouldBeOfType<OverrideNotFoundError>();

        void ItShouldKeepRatesOverride() => rates.Overrides.ShouldHaveSingleItem().Amount.Amount.ShouldBe(300m);
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    [Arguments(-1)]
    public void AMonthOutsideTheYearIsRefused(int month)
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, month, May2027);

        ItShouldSayItIsNotAMonth();

        void ItShouldSayItIsNotAMonth() => result.Error.ShouldBeOfType<InvalidMonthError>().Month.ShouldBe(month);
    }

    [Test]
    public void AMissingLineIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithLine();
        LineId missing = LineId.NewId();

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(missing, 6, May2027);

        ItShouldSayThereIsNoSuchLine();

        void ItShouldSayThereIsNoSuchLine() => result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(missing);
    }

    [Test]
    public void ALaterYearsOverrideCanBeRemovedInJanuary()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2028).Value;
        Line water = AddLine(budget, "Water");
        budget.Commit(1, [Amount(water, 700)], May2027);
        budget.Override(water.Id, 1, Rand(70), May2027);

        Result<PlannedAmount, BudgetError> result = budget.RemoveOverride(water.Id, 1, May2027);

        ItShouldRestoreJanuary();

        void ItShouldRestoreJanuary() => result.Value.Amount.Amount.ShouldBe(700m);
    }

    private static PlannedAmount Month(Line line, int month) => line.PlannedAmounts.Single(p => p.Month == month);

    private static decimal[] Planned(Line line)
    {
        decimal[] months = new decimal[12];
        foreach (PlannedAmount planned in line.PlannedAmounts)
        {
            months[planned.Month - 1] = planned.Amount.Amount;
        }

        return months;
    }

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static LineAmount Amount(Line line, decimal amount) => new(line.Id, Rand(amount));

    private static (BudgetAggregate Budget, Line Line) BudgetWithLine()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Line line = AddLine(budget, "Water");
        return (budget, line);
    }

    private static Line AddLine(BudgetAggregate budget, string name)
    {
        Category home = budget.Categories.FirstOrDefault(c => c.Name == "Home") ?? budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.ClearDomainEvents();
        return line;
    }
}
