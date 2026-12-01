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
/// Giving an event line amounts in chosen months, and taking them away, with the current month pinned.
/// </summary>
public sealed class BudgetEventAmountTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void AnEventLinePlansItsAmountInTheChosenMonthAndR0Elsewhere()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);

        ItShouldPlanTheAmountInSeptemberOnly();
        ItShouldAnswerWithTheMonth();
        ItShouldKeepTheAmount();
        ItShouldAnnounceIt();

        void ItShouldPlanTheAmountInSeptemberOnly() => Planned(service)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]);

        void ItShouldAnswerWithTheMonth() => result.Value.ShouldSatisfyAllConditions(
            p => p.Month.ShouldBe(9),
            p => p.Amount.Amount.ShouldBe(2400m),
            p => p.CalculatedAmount.Amount.ShouldBe(2400m));

        void ItShouldKeepTheAmount() => service.EventAmounts.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.Month.ShouldBe(9), e => e.Amount.Amount.ShouldBe(2400m));

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBeOfType<LineEventAmountSetEvent>()
            .ShouldSatisfyAllConditions(
                e => e.BudgetId.ShouldBe(budget.Id),
                e => e.LineId.ShouldBe(service.Id),
                e => e.Month.ShouldBe(9));
    }

    [Test]
    public void AnEventLineCanHaveAmountsInSeveralMonths()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        budget.SetEventAmount(service.Id, 6, Rand(500), May2027);
        budget.SetEventAmount(service.Id, 11, Rand(900), May2027);

        ItShouldPlanBothMonthsAndR0Elsewhere();

        void ItShouldPlanBothMonthsAndR0Elsewhere() => Planned(service)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 500m, 0m, 0m, 0m, 0m, 900m, 0m]);
    }

    [Test]
    public void SettingAMonthAgainReplacesItsAmount()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);

        budget.SetEventAmount(service.Id, 9, Rand(3100), May2027);

        ItShouldKeepOneAmountForSeptember();

        void ItShouldKeepOneAmountForSeptember() => service.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldHaveSingleItem().Amount.Amount.ShouldBe(3100m),
            l => Month(l, 9).Amount.Amount.ShouldBe(3100m));
    }

    [Test]
    public void TheCurrentMonthCanHaveAnAmount()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(service.Id, 5, Rand(150), May2027);

        ItShouldPlanIt();

        void ItShouldPlanIt() => result.Value.Amount.Amount.ShouldBe(150m);
    }

    [Test]
    public void AZeroAmountIsAllowed()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(service.Id, 7, Rand(0), May2027);

        ItShouldPlanR0();

        void ItShouldPlanR0() => result.Value.Amount.Amount.ShouldBe(0m);
    }

    [Test]
    public void AnEventLineIgnoresABaselineCommittedToIt()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);

        budget.Commit(5, [Amount(service, 100)], May2027);

        ItShouldStillPlanOnlyTheEventAmount();

        void ItShouldStillPlanOnlyTheEventAmount() => Planned(service)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 2400m, 0m, 0m, 0m]);
    }

    [Test]
    public void AnOverrideOnAnEventMonthWinsAndKeepsTheEventAmountBeneathIt()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);

        budget.Override(service.Id, 9, Rand(1000), May2027);

        ItShouldPlanTheOverrideOverTheEventAmount();

        void ItShouldPlanTheOverrideOverTheEventAmount() => Month(service, 9).ShouldSatisfyAllConditions(
            p => p.Amount.Amount.ShouldBe(1000m),
            p => p.CalculatedAmount.Amount.ShouldBe(2400m));
    }

    [Test]
    public void AFrozenMonthIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(service.Id, 4, Rand(100), May2027);

        ItShouldSayTheMonthIsFrozen();
        ItShouldChangeNothing();

        void ItShouldSayTheMonthIsFrozen() => result.Error.ShouldBeOfType<EventAmountMonthFrozenError>().Month.ShouldBe(4);

        void ItShouldChangeNothing() => service.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldBeEmpty(),
            l => l.PlannedAmounts.ShouldBeEmpty(),
            _ => budget.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void AnEarlierYearsMonthsAreAllFrozen()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2026).Value;
        Line service = AddLine(budget, "Car service", LineType.Event);

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(service.Id, 12, Rand(100), May2027);

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<EventAmountMonthFrozenError>();
    }

    [Test]
    [Arguments(LineType.Fixed)]
    [Arguments(LineType.Variable)]
    [Arguments(LineType.Provision)]
    public void AnAmountInAMonthIsRefusedOnAnyOtherLineType(LineType lineType)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Line water = AddLine(budget, "Water", lineType);

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(water.Id, 9, Rand(100), May2027);

        ItShouldSayItIsNotAnEventLine();
        ItShouldChangeNothing();

        void ItShouldSayItIsNotAnEventLine() => result.Error.ShouldBeOfType<NotAnEventLineError>().LineId.ShouldBe(water.Id);

        void ItShouldChangeNothing() => water.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldBeEmpty(),
            l => l.PlannedAmounts.ShouldBeEmpty(),
            _ => budget.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void ALineEditedAwayFromEventStopsPlanningItsEventAmounts()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);
        budget.EditLine(
            service.Id,
            new LineChanges(LineType: LineType.Fixed),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>());

        budget.Commit(5, [Amount(service, 100)], May2027);

        ItShouldPlanTheBaselineNotTheEventAmount();

        void ItShouldPlanTheBaselineNotTheEventAmount() => Planned(service)
            .ShouldBe([0m, 0m, 0m, 0m, 100m, 100m, 100m, 100m, 100m, 100m, 100m, 100m]);
    }

    [Test]
    public void ANegativeAmountIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(service.Id, 9, Rand(-1), May2027);

        ItShouldSayTheAmountIsInvalid();
        ItShouldChangeNothing();

        void ItShouldSayTheAmountIsInvalid() => result.Error.ShouldBeOfType<InvalidEventAmountError>();

        void ItShouldChangeNothing() => service.EventAmounts.ShouldBeEmpty();
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    [Arguments(-1)]
    public void AMonthOutsideTheYearIsRefused(int month)
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(service.Id, month, Rand(100), May2027);

        ItShouldSayItIsNotAMonth();

        void ItShouldSayItIsNotAMonth() => result.Error.ShouldBeOfType<InvalidMonthError>().Month.ShouldBe(month);
    }

    [Test]
    public void AMissingLineIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithEventLine();
        LineId missing = LineId.NewId();

        Result<PlannedAmount, BudgetError> result = budget.SetEventAmount(missing, 9, Rand(100), May2027);

        ItShouldSayThereIsNoSuchLine();

        void ItShouldSayThereIsNoSuchLine() => result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(missing);
    }

    [Test]
    public void RemovingAnAmountMakesTheMonthPlanR0Again()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 6, Rand(500), May2027);
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);
        budget.ClearDomainEvents();

        Result<PlannedAmount, BudgetError> result = budget.RemoveEventAmount(service.Id, 9, May2027);

        ItShouldPlanR0InSeptemberAndKeepJune();
        ItShouldAnswerWithTheMonth();
        ItShouldKeepOnlyJunesAmount();
        ItShouldAnnounceIt();

        void ItShouldPlanR0InSeptemberAndKeepJune() => Planned(service)
            .ShouldBe([0m, 0m, 0m, 0m, 0m, 500m, 0m, 0m, 0m, 0m, 0m, 0m]);

        void ItShouldAnswerWithTheMonth() => result.Value.ShouldSatisfyAllConditions(
            p => p.Month.ShouldBe(9),
            p => p.Amount.Amount.ShouldBe(0m));

        void ItShouldKeepOnlyJunesAmount() => service.EventAmounts.ShouldHaveSingleItem().Month.ShouldBe(6);

        void ItShouldAnnounceIt() => budget.DomainEvents.ShouldHaveSingleItem()
            .ShouldBeOfType<LineEventAmountRemovedEvent>()
            .ShouldSatisfyAllConditions(
                e => e.BudgetId.ShouldBe(budget.Id),
                e => e.LineId.ShouldBe(service.Id),
                e => e.Month.ShouldBe(9));
    }

    [Test]
    public void RemovingAnAmountKeepsTheMonthsOverride()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);
        budget.Override(service.Id, 9, Rand(1000), May2027);

        budget.RemoveEventAmount(service.Id, 9, May2027);

        ItShouldStillPlanTheOverrideOverR0();

        void ItShouldStillPlanTheOverrideOverR0() => Month(service, 9).ShouldSatisfyAllConditions(
            p => p.Amount.Amount.ShouldBe(1000m),
            p => p.CalculatedAmount.Amount.ShouldBe(0m));
    }

    [Test]
    public void AMonthCanGetAnAmountAgainOnceItsAmountIsRemoved()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);
        budget.RemoveEventAmount(service.Id, 9, May2027);

        budget.SetEventAmount(service.Id, 9, Rand(700), May2027);

        ItShouldPlanTheNewAmount();

        void ItShouldPlanTheNewAmount() => Month(service, 9).Amount.Amount.ShouldBe(700m);
    }

    [Test]
    public void RemovingAMonthWithoutAnAmountIsRefusedAndKeepsTheOtherAmounts()
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();
        budget.SetEventAmount(service.Id, 6, Rand(500), May2027);
        budget.ClearDomainEvents();

        Result<PlannedAmount, BudgetError> result = budget.RemoveEventAmount(service.Id, 9, May2027);

        ItShouldSayThereIsNoAmount();
        ItShouldKeepJunesAmount();
        ItShouldAnnounceNothing();

        void ItShouldSayThereIsNoAmount() => result.Error.ShouldBeOfType<EventAmountNotFoundError>()
            .ShouldSatisfyAllConditions(e => e.LineId.ShouldBe(service.Id), e => e.Month.ShouldBe(9));

        void ItShouldKeepJunesAmount() => service.EventAmounts.ShouldHaveSingleItem().Month.ShouldBe(6);

        void ItShouldAnnounceNothing() => budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void RemovingAFrozenMonthsAmountIsRefusedAndKeepsIt()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Line service = AddLine(budget, "Car service", LineType.Event);
        DateOnly march = new(2027, 3, 1);
        budget.SetEventAmount(service.Id, 3, Rand(250), march);

        Result<PlannedAmount, BudgetError> result = budget.RemoveEventAmount(service.Id, 3, May2027);

        ItShouldSayTheMonthIsFrozen();
        ItShouldKeepTheAmountAndWhatMarchPlans();

        void ItShouldSayTheMonthIsFrozen() => result.Error.ShouldBeOfType<EventAmountMonthFrozenError>().Month.ShouldBe(3);

        void ItShouldKeepTheAmountAndWhatMarchPlans() => service.ShouldSatisfyAllConditions(
            l => l.EventAmounts.ShouldHaveSingleItem().Amount.Amount.ShouldBe(250m),
            l => Month(l, 3).Amount.Amount.ShouldBe(250m));
    }

    [Test]
    public void RemovingAnAmountFromAnotherLineTypeIsRefused()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Line water = AddLine(budget, "Water", LineType.Fixed);

        Result<PlannedAmount, BudgetError> result = budget.RemoveEventAmount(water.Id, 9, May2027);

        ItShouldSayItIsNotAnEventLine();

        void ItShouldSayItIsNotAnEventLine() => result.Error.ShouldBeOfType<NotAnEventLineError>().LineId.ShouldBe(water.Id);
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public void RemovingAMonthOutsideTheYearIsRefused(int month)
    {
        (BudgetAggregate budget, Line service) = BudgetWithEventLine();

        Result<PlannedAmount, BudgetError> result = budget.RemoveEventAmount(service.Id, month, May2027);

        ItShouldSayItIsNotAMonth();

        void ItShouldSayItIsNotAMonth() => result.Error.ShouldBeOfType<InvalidMonthError>().Month.ShouldBe(month);
    }

    [Test]
    public void RemovingFromAMissingLineIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithEventLine();
        LineId missing = LineId.NewId();

        Result<PlannedAmount, BudgetError> result = budget.RemoveEventAmount(missing, 9, May2027);

        ItShouldSayThereIsNoSuchLine();

        void ItShouldSayThereIsNoSuchLine() => result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(missing);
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

    private static (BudgetAggregate Budget, Line Line) BudgetWithEventLine()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Line line = AddLine(budget, "Car service", LineType.Event);
        return (budget, line);
    }

    private static Line AddLine(BudgetAggregate budget, string name, LineType lineType)
    {
        Category home = budget.Categories.FirstOrDefault(c => c.Name == "Home") ?? budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, lineType, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.ClearDomainEvents();
        return line;
    }
}
