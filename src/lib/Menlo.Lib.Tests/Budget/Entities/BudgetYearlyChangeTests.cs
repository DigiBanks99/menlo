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
/// Yearly changes on a budget line, with the current month pinned.
/// </summary>
public sealed class BudgetYearlyChangeTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void APercentageFromJuneRaisesJuneOnwardsAndKeepsItsRate()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.ClearDomainEvents();

        Result<YearlyChange, BudgetError> result = budget.AddYearlyChange(water.Id, 6, 10m, null, May2027);

        ItShouldRaiseJuneOnwards();
        ItShouldKeepTheRate();
        ItShouldAnnounceIt();

        void ItShouldRaiseJuneOnwards() => Planned(water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m, 1100m]);

        void ItShouldKeepTheRate() => result.Value.ShouldSatisfyAllConditions(
            y => y.FromMonth.ShouldBe(6),
            y => y.Percent.ShouldBe(10m),
            y => y.Amount.ShouldBeNull(),
            _ => water.YearlyChanges.ShouldHaveSingleItem().Id.ShouldBe(result.Value.Id));

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineYearlyChangeAddedEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.LineId.ShouldBe(water.Id), e => e.FromMonth.ShouldBe(6));
    }

    [Test]
    public void AnAmountFromAugustAddsItFromAugustOnwards()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);

        Result<YearlyChange, BudgetError> result = budget.AddYearlyChange(water.Id, 8, null, Rand(150), May2027);

        ItShouldAddItFromAugustOnwards();
        ItShouldKeepTheAmount();

        void ItShouldAddItFromAugustOnwards() => Planned(water)
            .ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1000m, 1150m, 1150m, 1150m, 1150m, 1150m]);

        void ItShouldKeepTheAmount() => result.Value.ShouldSatisfyAllConditions(
            y => y.Percent.ShouldBeNull(),
            y => y.Amount.ShouldBe(Rand(150)));
    }

    [Test]
    public void YearlyChangesStackInTheOrderOfTheMonthsTheyStartIn()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);

        budget.AddYearlyChange(water.Id, 9, 10m, null, May2027);
        budget.AddYearlyChange(water.Id, 7, null, Rand(100), May2027);

        // 1000, then +100 from July, then +10% from September: 1100 then 1210
        Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1000m, 1000m, 1100m, 1100m, 1210m, 1210m, 1210m, 1210m]);
    }

    [Test]
    public void AYearlyChangeSitsOnTopOfLaterDatedChanges()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.AddYearlyChange(water.Id, 6, 10m, null, May2027);

        budget.Commit(9, [Amount(water, 2000)], May2027);

        Planned(water).ShouldBe([0m, 0m, 0m, 0m, 1000m, 1100m, 1100m, 1100m, 2200m, 2200m, 2200m, 2200m]);
    }

    [Test]
    public void AnOverrideStaysOnTopOfAYearlyChange()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.Override(water.Id, 7, Rand(50), May2027);

        budget.AddYearlyChange(water.Id, 6, 10m, null, May2027);

        ItShouldKeepTheOverride();
        ItShouldKeepTheCalculatedAmountBeneathIt();

        void ItShouldKeepTheOverride() => Planned(water)[6].ShouldBe(50m);

        void ItShouldKeepTheCalculatedAmountBeneathIt() => water.PlannedAmounts.Single(p => p.Month == 7)
            .CalculatedAmount.Amount.ShouldBe(1100m);
    }

    [Test]
    public void AFallingYearlyChangeNeverTakesALineBelowZero()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 100)], May2027);

        budget.AddYearlyChange(water.Id, 6, null, Rand(-500), May2027);

        Planned(water).Skip(5).ShouldAllBe(amount => amount == 0m);
    }

    [Test]
    public void ARoundedPercentageIsRoundedToTheCent()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 333.33m)], May2027);

        budget.AddYearlyChange(water.Id, 6, 7.5m, null, May2027);

        Planned(water)[5].ShouldBe(358.33m);
    }

    [Test]
    public void AYearlyChangeStartingInThePastIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);
        budget.ClearDomainEvents();

        Result<YearlyChange, BudgetError> result = budget.AddYearlyChange(water.Id, 4, 10m, null, May2027);

        result.Error.ShouldBeOfType<YearlyChangeMonthFrozenError>().Month.ShouldBe(4);
        water.YearlyChanges.ShouldBeEmpty();
        budget.DomainEvents.ShouldBeEmpty();
        Planned(water).Skip(4).ShouldAllBe(amount => amount == 1000m);
    }

    [Test]
    public void AYearlyChangeStartingInTheCurrentMonthIsAllowed()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [Amount(water, 1000)], May2027);

        budget.AddYearlyChange(water.Id, 5, 10m, null, May2027).IsSuccess.ShouldBeTrue();

        Planned(water).Skip(4).ShouldAllBe(amount => amount == 1100m);
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public void AMonthOutsideTheYearIsRefused(int month)
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<YearlyChange, BudgetError> result = budget.AddYearlyChange(water.Id, month, 10m, null, May2027);

        result.Error.ShouldBeOfType<InvalidMonthError>().Month.ShouldBe(month);
    }

    [Test]
    public void AYearlyChangeNeedsExactlyOneOfAPercentageOrAnAmount()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<YearlyChange, BudgetError> neither = budget.AddYearlyChange(water.Id, 6, null, null, May2027);
        Result<YearlyChange, BudgetError> both = budget.AddYearlyChange(water.Id, 6, 10m, Rand(100), May2027);

        neither.Error.ShouldBeOfType<InvalidYearlyChangeError>();
        both.Error.ShouldBeOfType<InvalidYearlyChangeError>();
        water.YearlyChanges.ShouldBeEmpty();
    }

    [Test]
    public void APercentageBelowMinusOneHundredIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        budget.AddYearlyChange(water.Id, 6, -100.01m, null, May2027).Error.ShouldBeOfType<InvalidYearlyChangeError>();
        budget.AddYearlyChange(water.Id, 6, -100m, null, May2027).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ALineTheBudgetDoesNotHaveIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithLine();
        LineId unknown = LineId.NewId();

        Result<YearlyChange, BudgetError> result = budget.AddYearlyChange(unknown, 6, 10m, null, May2027);

        result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(unknown);
    }

    [Test]
    public void RemovingAYearlyChangeRecalculatesFromTheCurrentMonthOnly()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(1, [Amount(water, 1000)], new DateOnly(2027, 1, 1));
        YearlyChange yearly = budget.AddYearlyChange(water.Id, 3, 10m, null, new DateOnly(2027, 1, 1)).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveYearlyChange(water.Id, yearly.Id, May2027);

        ItShouldBeRemoved();
        ItShouldKeepTheFrozenMonthsAsTheyWere();
        ItShouldLeaveOutTheRiseFromTheCurrentMonth();
        ItShouldAnnounceIt();

        void ItShouldBeRemoved()
        {
            result.IsSuccess.ShouldBeTrue();
            water.YearlyChanges.ShouldBeEmpty();
        }

        void ItShouldKeepTheFrozenMonthsAsTheyWere() => Planned(water).Take(4)
            .ShouldBe([1000m, 1000m, 1100m, 1100m]);

        void ItShouldLeaveOutTheRiseFromTheCurrentMonth() => Planned(water).Skip(4).ShouldAllBe(amount => amount == 1000m);

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineYearlyChangeRemovedEvent>().ShouldHaveSingleItem()
            .YearlyChangeId.ShouldBe(yearly.Id);
    }

    [Test]
    public void RemovingAYearlyChangeTheLineDoesNotHaveIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        YearlyChangeId unknown = YearlyChangeId.NewId();

        UnitResult<BudgetError> result = budget.RemoveYearlyChange(water.Id, unknown, May2027);

        result.Error.ShouldBeOfType<YearlyChangeNotFoundError>().YearlyChangeId.ShouldBe(unknown);
    }

    [Test]
    public void RemovingFromALineTheBudgetDoesNotHaveIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithLine();
        LineId unknown = LineId.NewId();

        UnitResult<BudgetError> result = budget.RemoveYearlyChange(unknown, YearlyChangeId.NewId(), May2027);

        result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(unknown);
    }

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
