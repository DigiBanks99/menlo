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
/// Overriding one month of a budget line, with the current month pinned.
/// </summary>
public sealed class BudgetOverrideTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void AnOverrideReplacesOneMonthAndKeepsTheCalculatedAmount()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.ClearDomainEvents();

        Result<PlannedAmount, BudgetError> result = budget.Override(water.Id, 7, Rand(1800), May2027);

        ItShouldPlanTheOverrideInJulyOnly();
        ItShouldKeepTheCalculatedAmountBeneathIt();
        ItShouldKeepTheOverride();
        ItShouldAnnounceIt();

        void ItShouldPlanTheOverrideInJulyOnly() => Planned(water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1800m, 1000m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldKeepTheCalculatedAmountBeneathIt() => result.Value.ShouldSatisfyAllConditions(
            p => p.Month.ShouldBe(7),
            p => p.Amount.Amount.ShouldBe(1800m),
            p => p.CalculatedAmount.Amount.ShouldBe(1000m));

        void ItShouldKeepTheOverride() => water.Overrides.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(o => o.Month.ShouldBe(7), o => o.Amount.Amount.ShouldBe(1800m));

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineOverriddenEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.LineId.ShouldBe(water.Id), e => e.Month.ShouldBe(7));
    }

    [Test]
    public void AnOverrideSurvivesALaterDatedChange()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.Override(water.Id, 9, Rand(50), May2027);

        budget.Commit(6, [Amount(water, 1200)], May2027);

        ItShouldStillPlanTheOverrideInSeptember();
        ItShouldMoveTheCalculatedAmountBeneathIt();
        ItShouldPlanTheOtherMonthsFromTheNewBaseline();

        void ItShouldStillPlanTheOverrideInSeptember() => Month(water, 9).Amount.Amount.ShouldBe(50m);

        void ItShouldMoveTheCalculatedAmountBeneathIt() => Month(water, 9).CalculatedAmount.Amount.ShouldBe(1200m);

        void ItShouldPlanTheOtherMonthsFromTheNewBaseline() => Planned(water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1200m, 1200m, 1200m, 50m, 1200m, 1200m, 1200m]);
    }

    [Test]
    public void OverridingAMonthAgainReplacesItsOverride()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Override(water.Id, 6, Rand(300), May2027);

        budget.Override(water.Id, 6, Rand(0), May2027);

        ItShouldHaveOneOverrideAtTheNewAmount();

        void ItShouldHaveOneOverrideAtTheNewAmount() => water.Overrides.ShouldHaveSingleItem()
            .Amount.Amount.ShouldBe(0m);
    }

    [Test]
    public void AMonthWithoutAnOverridePlansItsCalculatedAmount()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        budget.Commit(5, [Amount(water, 400)], May2027);

        ItShouldPlanWhatIsCalculated();

        void ItShouldPlanWhatIsCalculated() => water.PlannedAmounts.ShouldAllBe(p => p.Amount == p.CalculatedAmount);
    }

    [Test]
    public void TheCurrentMonthCanBeOverridden()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<PlannedAmount, BudgetError> result = budget.Override(water.Id, 5, Rand(10), May2027);

        ItShouldBeOverridden();

        void ItShouldBeOverridden() => result.Value.Amount.Amount.ShouldBe(10m);
    }

    [Test]
    public void AMonthBeforeTheCurrentMonthIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<PlannedAmount, BudgetError> result = budget.Override(water.Id, 4, Rand(10), May2027);

        ItShouldBeRefused();
        ItShouldChangeNothing();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<OverrideMonthFrozenError>()
            .Code.ShouldBe("Budget.OverrideMonthFrozen");

        void ItShouldChangeNothing() => budget.ShouldSatisfyAllConditions(
            _ => water.Overrides.ShouldBeEmpty(),
            _ => water.PlannedAmounts.ShouldBeEmpty(),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void AMonthOutsideTheYearANegativeAmountAndAMissingLineAreRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<PlannedAmount, BudgetError> thirteen = budget.Override(water.Id, 13, Rand(1), May2027);
        Result<PlannedAmount, BudgetError> negative = budget.Override(water.Id, 6, Rand(-1), May2027);
        Result<PlannedAmount, BudgetError> missing = budget.Override(LineId.NewId(), 6, Rand(1), May2027);

        ItShouldRefuseEachForItsReason();
        ItShouldKeepNoOverride();

        void ItShouldRefuseEachForItsReason() => budget.ShouldSatisfyAllConditions(
            _ => thirteen.Error.ShouldBeOfType<InvalidMonthError>(),
            _ => negative.Error.ShouldBeOfType<InvalidOverrideError>(),
            _ => missing.Error.ShouldBeOfType<LineNotFoundError>());

        void ItShouldKeepNoOverride() => water.Overrides.ShouldBeEmpty();
    }

    [Test]
    public void ARecalculationLeavesAFrozenOverriddenMonthAsItWas()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        DateOnly march = new(2027, 3, 1);
        budget.Commit(3, [Amount(water, 100)], march);
        budget.Override(water.Id, 3, Rand(250), march);

        budget.Commit(5, [Amount(water, 500)], May2027);

        ItShouldKeepMarchsOverrideAndCalculatedAmount();

        void ItShouldKeepMarchsOverrideAndCalculatedAmount() => Month(water, 3).ShouldSatisfyAllConditions(
            p => p.Amount.Amount.ShouldBe(250m),
            p => p.CalculatedAmount.Amount.ShouldBe(100m));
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
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.ClearDomainEvents();
        return (budget, line);
    }
}
