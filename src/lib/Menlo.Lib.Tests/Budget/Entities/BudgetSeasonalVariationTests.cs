using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Seasonal variations on a budget line, with the current month pinned.
/// </summary>
public sealed class BudgetSeasonalVariationTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly February2027 = new(2027, 2, 1);
    private static readonly DateOnly July2027 = new(2027, 7, 1);

    [Test]
    public void APercentageInChosenMonthsAppliesInThoseMonthsOnly()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        budget.ClearDomainEvents();

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(power.Id, [6, 7, 8], 25m, null, February2027);

        ItShouldRaiseTheChosenMonthsOnly();
        ItShouldKeepTheRateAndTheMonths();
        ItShouldAnnounceIt();

        void ItShouldRaiseTheChosenMonthsOnly() => Planned(power)
            .ShouldBe([0m, 1000m, 1000m, 1000m, 1000m, 1250m, 1250m, 1250m, 1000m, 1000m, 1000m, 1000m]);

        void ItShouldKeepTheRateAndTheMonths() => result.Value.ShouldSatisfyAllConditions(
            v => v.Months.ShouldBe([6, 7, 8]),
            v => v.Percent.ShouldBe(25m),
            v => v.Amount.ShouldBeNull(),
            _ => power.SeasonalVariations.ShouldHaveSingleItem().Id.ShouldBe(result.Value.Id));

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineSeasonalVariationAddedEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.LineId.ShouldBe(power.Id), e => e.Months.ShouldBe([6, 7, 8]));
    }

    [Test]
    public void AnAmountInChosenMonthsAddsItInThoseMonthsOnly()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(power.Id, [12, 1, 3], null, Rand(-200), February2027);

        ItShouldSubtractItInTheChosenMonthsOnly();
        ItShouldKeepTheAmount();

        void ItShouldSubtractItInTheChosenMonthsOnly() => Planned(power)
            .ShouldBe([0m, 1000m, 800m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 1000m, 800m]);

        void ItShouldKeepTheAmount() => result.Value.ShouldSatisfyAllConditions(
            v => v.Percent.ShouldBeNull(),
            v => v.Amount.ShouldBe(Rand(-200)),
            v => v.Months.ShouldBe([1, 3, 12])); // earliest first, whatever order they came in
    }

    [Test]
    public void AVariationIsRelativeSoALaterCommitMovesTheMonthsItShapesToo()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        budget.AddSeasonalVariation(power.Id, [6, 7], 10m, null, February2027);

        budget.Commit(7, [Amount(power, 2000)], February2027);

        // June keeps the old baseline plus 10%, from July the new baseline plus 10%
        Planned(power).ShouldBe([0m, 1000m, 1000m, 1000m, 1000m, 1100m, 2200m, 2000m, 2000m, 2000m, 2000m, 2000m]);
    }

    [Test]
    public void LayersStackInOrderYearlyThenConditionalThenSeasonalThenOverride()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        budget.AddYearlyChange(power.Id, 4, 10m, null, February2027);
        Trigger trigger = budget.AddTrigger("New school", 5, February2027).Value;
        budget.AddConditionalChange(power.Id, trigger.Id, null, Rand(100), February2027);
        budget.AddSeasonalVariation(power.Id, [6, 7], 50m, null, February2027);
        budget.Override(power.Id, 7, Rand(42), February2027);

        // June: 1000 +10% = 1100, +100 once the trigger has come = 1200, +50% in season = 1800.
        // July is overridden, and keeps what the layers beneath work out
        Planned(power).ShouldBe([0m, 1000m, 1000m, 1100m, 1200m, 1800m, 42m, 1200m, 1200m, 1200m, 1200m, 1200m]);
        power.PlannedAmounts.Single(p => p.Month == 7).CalculatedAmount.Amount.ShouldBe(1800m);
    }

    [Test]
    public void SeveralVariationsOnTheSameMonthStackAndTheOrderTheyWereAddedInDoesNotMatter()
    {
        (BudgetAggregate first, Line firstLine) = BudgetWithLine();
        (BudgetAggregate second, Line secondLine) = BudgetWithLine();
        first.Commit(2, [Amount(firstLine, 1000)], February2027);
        second.Commit(2, [Amount(secondLine, 1000)], February2027);

        first.AddSeasonalVariation(firstLine.Id, [6], 10m, null, February2027);
        first.AddSeasonalVariation(firstLine.Id, [6, 7], null, Rand(100), February2027);
        second.AddSeasonalVariation(secondLine.Id, [6, 7], null, Rand(100), February2027);
        second.AddSeasonalVariation(secondLine.Id, [6], 10m, null, February2027);

        Planned(firstLine).ShouldBe(Planned(secondLine));
        Planned(firstLine)[5].ShouldBe(1200m); // 1000 +10%, then +100
        Planned(firstLine)[6].ShouldBe(1100m);
    }

    [Test]
    public void AFallingVariationNeverTakesALineBelowZero()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 100)], February2027);

        budget.AddSeasonalVariation(power.Id, [6], null, Rand(-500), February2027);

        Planned(power)[5].ShouldBe(0m);
        Planned(power)[4].ShouldBe(100m);
    }

    [Test]
    public void AVariationOfMinusOneHundredPercentPlansNothingInItsMonths()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);

        budget.AddSeasonalVariation(power.Id, [3], -100m, null, February2027).IsSuccess.ShouldBeTrue();

        Planned(power)[2].ShouldBe(0m);
        Planned(power)[3].ShouldBe(1000m);
    }

    [Test]
    public void AVariationNamingFrozenMonthsAppliesToItsOpenMonthsOnlyAndFrozenMonthsKeepTheirAmounts()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(1, [Amount(power, 1000)], new DateOnly(2027, 1, 1));

        // July is the current month: March is frozen, July and December are open
        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(power.Id, [3, 7, 12], 20m, null, July2027);

        ItShouldBeAdded();
        ItShouldLeaveTheFrozenMonthAlone();
        ItShouldShapeTheOpenMonths();
        ItShouldKeepEveryChosenMonthOnTheVariation();

        void ItShouldBeAdded() => result.IsSuccess.ShouldBeTrue();

        void ItShouldLeaveTheFrozenMonthAlone() => Planned(power)[2].ShouldBe(1000m);

        void ItShouldShapeTheOpenMonths() => Planned(power).Skip(6).Where((_, index) => index is 0 or 5)
            .ShouldAllBe(amount => amount == 1200m);

        void ItShouldKeepEveryChosenMonthOnTheVariation() => result.Value.Months.ShouldBe([3, 7, 12]);
    }

    [Test]
    public void AVariationIsNotCountedAsShapingAMonthThatWasFrozenWhenItWasAdded()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(1, [Amount(power, 1000)], new DateOnly(2027, 1, 1));
        SeasonalVariation variation = budget.AddSeasonalVariation(power.Id, [3, 7], 20m, null, July2027).Value;

        variation.AppliesIn(3).ShouldBeFalse();
        variation.AppliesIn(7).ShouldBeTrue();
        variation.AppliesIn(8).ShouldBeFalse(); // not one of its months
    }

    [Test]
    public void AVariationWhoseMonthsAreAllFrozenIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(1, [Amount(power, 1000)], new DateOnly(2027, 1, 1));
        budget.ClearDomainEvents();

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(power.Id, [3, 6], 20m, null, July2027);

        result.Error.ShouldBeOfType<SeasonalVariationMonthsFrozenError>();
        power.SeasonalVariations.ShouldBeEmpty();
        budget.DomainEvents.ShouldBeEmpty();
        Planned(power).ShouldAllBe(amount => amount == 1000m);
    }

    [Test]
    public void AVariationInTheCurrentMonthAloneIsAllowed()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(1, [Amount(power, 1000)], new DateOnly(2027, 1, 1));

        budget.AddSeasonalVariation(power.Id, [7], 10m, null, July2027).IsSuccess.ShouldBeTrue();

        Planned(power)[6].ShouldBe(1100m);
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    [Arguments(-1)]
    public void AMonthOutsideTheYearIsRefused(int month)
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(power.Id, [6, month], 10m, null, February2027);

        result.Error.ShouldBeOfType<InvalidMonthError>().Month.ShouldBe(month);
        power.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public void AVariationNeedsAtLeastOneMonth()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(power.Id, [], 10m, null, February2027);

        result.Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        power.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public void AVariationCannotNameTheSameMonthTwice()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(power.Id, [6, 7, 6], 10m, null, February2027);

        result.Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        power.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public void AVariationNeedsExactlyOneOfAPercentageOrAnAmount()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();

        Result<SeasonalVariation, BudgetError> neither = budget.AddSeasonalVariation(power.Id, [6], null, null, February2027);
        Result<SeasonalVariation, BudgetError> both = budget.AddSeasonalVariation(power.Id, [6], 10m, Rand(100), February2027);

        neither.Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        both.Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        power.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public void APercentageBelowMinusOneHundredIsRefused()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();

        budget.AddSeasonalVariation(power.Id, [6], -100.01m, null, February2027).Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        power.SeasonalVariations.ShouldBeEmpty();
    }

    [Test]
    public void ALineTheBudgetDoesNotHaveIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithLine();
        LineId unknown = LineId.NewId();

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(unknown, [6], 10m, null, February2027);

        result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(unknown);
    }

    [Test]
    public void AnEventLineHasNoBaselineToVaryAndRefusesAVariation()
    {
        (BudgetAggregate budget, Line service) = BudgetWithLine(LineType.Event);
        budget.SetEventAmount(service.Id, 6, Rand(500), February2027);
        budget.ClearDomainEvents();

        Result<SeasonalVariation, BudgetError> result = budget.AddSeasonalVariation(service.Id, [6], 10m, null, February2027);

        result.Error.ShouldBeOfType<InvalidSeasonalVariationError>();
        service.SeasonalVariations.ShouldBeEmpty();
        budget.DomainEvents.ShouldBeEmpty();
        Planned(service)[5].ShouldBe(500m);
    }

    [Test]
    public void ALineNobodyHasCommittedPlansNothingEvenInASeasonalMonth()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();

        budget.AddSeasonalVariation(power.Id, [6], 50m, null, February2027).IsSuccess.ShouldBeTrue();

        Planned(power).ShouldAllBe(amount => amount == 0m);
    }

    [Test]
    public void RemovingAVariationRecalculatesFromTheCurrentMonthOnly()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(1, [Amount(power, 1000)], new DateOnly(2027, 1, 1));
        SeasonalVariation variation = budget.AddSeasonalVariation(power.Id, [3, 7, 9], 10m, null, new DateOnly(2027, 1, 1)).Value;
        budget.ClearDomainEvents();

        UnitResult<BudgetError> result = budget.RemoveSeasonalVariation(power.Id, variation.Id, July2027);

        ItShouldBeRemoved();
        ItShouldKeepTheFrozenMonthAsItWas();
        ItShouldLeaveOutTheRiseFromTheCurrentMonth();
        ItShouldAnnounceIt();

        void ItShouldBeRemoved()
        {
            result.IsSuccess.ShouldBeTrue();
            power.SeasonalVariations.ShouldBeEmpty();
        }

        void ItShouldKeepTheFrozenMonthAsItWas() => Planned(power)[2].ShouldBe(1100m);

        void ItShouldLeaveOutTheRiseFromTheCurrentMonth() => Planned(power).Skip(6).ShouldAllBe(amount => amount == 1000m);

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineSeasonalVariationRemovedEvent>().ShouldHaveSingleItem()
            .SeasonalVariationId.ShouldBe(variation.Id);
    }

    [Test]
    public void RemovingOneVariationLeavesTheOthersApplied()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        SeasonalVariation summer = budget.AddSeasonalVariation(power.Id, [6], 10m, null, February2027).Value;
        budget.AddSeasonalVariation(power.Id, [12], 20m, null, February2027);

        budget.RemoveSeasonalVariation(power.Id, summer.Id, February2027);

        Planned(power)[5].ShouldBe(1000m);
        Planned(power)[11].ShouldBe(1200m);
    }

    [Test]
    public void RemovingAVariationTheLineDoesNotHaveIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        budget.AddSeasonalVariation(power.Id, [6], 10m, null, February2027);
        budget.ClearDomainEvents();
        SeasonalVariationId unknown = SeasonalVariationId.NewId();

        UnitResult<BudgetError> result = budget.RemoveSeasonalVariation(power.Id, unknown, February2027);

        result.Error.ShouldBeOfType<SeasonalVariationNotFoundError>().SeasonalVariationId.ShouldBe(unknown);
        power.SeasonalVariations.ShouldHaveSingleItem();
        budget.DomainEvents.ShouldBeEmpty();
        Planned(power)[5].ShouldBe(1100m);
    }

    [Test]
    public void RemovingTheSameVariationTwiceIsRefusedTheSecondTime()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        SeasonalVariation variation = budget.AddSeasonalVariation(power.Id, [6], 10m, null, February2027).Value;

        budget.RemoveSeasonalVariation(power.Id, variation.Id, February2027).IsSuccess.ShouldBeTrue();
        UnitResult<BudgetError> again = budget.RemoveSeasonalVariation(power.Id, variation.Id, February2027);

        again.Error.ShouldBeOfType<SeasonalVariationNotFoundError>();
    }

    [Test]
    public void RemovingFromALineTheBudgetDoesNotHaveIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithLine();
        LineId unknown = LineId.NewId();

        UnitResult<BudgetError> result = budget.RemoveSeasonalVariation(unknown, SeasonalVariationId.NewId(), February2027);

        result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(unknown);
    }

    [Test]
    public void AVariationIsReportedAsALayerInItsMonthsOnly()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        budget.AddSeasonalVariation(power.Id, [6, 7], 10m, null, February2027);

        LayersOf(power, 5).ShouldBe([PlanLayer.Baseline]);
        LayersOf(power, 6).ShouldBe([PlanLayer.Baseline, PlanLayer.SeasonalVariation]);
        LayersOf(power, 7).ShouldBe([PlanLayer.Baseline, PlanLayer.SeasonalVariation]);
        LayersOf(power, 8).ShouldBe([PlanLayer.Baseline]);
    }

    [Test]
    public void AMonthFrozenWhenTheVariationWasAddedDoesNotReportItsLayer()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(1, [Amount(power, 1000)], new DateOnly(2027, 1, 1));
        budget.AddSeasonalVariation(power.Id, [3, 7], 10m, null, July2027);

        LayersOf(power, 3).ShouldBe([PlanLayer.Baseline]);
        LayersOf(power, 7).ShouldBe([PlanLayer.Baseline, PlanLayer.SeasonalVariation]);
    }

    [Test]
    public void AnOverrideOnAVariationMonthSitsOnTopAndReportsBothLayers()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine();
        budget.Commit(2, [Amount(power, 1000)], February2027);
        budget.AddSeasonalVariation(power.Id, [6], 10m, null, February2027);
        budget.Override(power.Id, 6, Rand(5), February2027);

        LayersOf(power, 6).ShouldBe([PlanLayer.Baseline, PlanLayer.SeasonalVariation, PlanLayer.Override]);
        Planned(power)[5].ShouldBe(5m);
    }

    private static IReadOnlyList<PlanLayer> LayersOf(Line line, int month) => PlanCalculator.LayersFor(
        line.Changes,
        line.YearlyChanges,
        line.ConditionalChanges,
        new Dictionary<TriggerId, int>(),
        line.Overrides,
        line.LineType == LineType.Event ? line.EventAmounts : null,
        month,
        line.SeasonalVariations);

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

    private static (BudgetAggregate Budget, Line Line) BudgetWithLine(LineType type = LineType.Fixed)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "Electricity", LineDirection.Expense, type, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.ClearDomainEvents();
        return (budget, line);
    }
}
