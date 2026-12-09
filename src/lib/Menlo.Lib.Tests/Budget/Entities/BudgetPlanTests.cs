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
/// Committing monthly amounts to a budget's lines, with the current month pinned.
/// </summary>
public sealed class BudgetPlanTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void AChangeFromMarchSetsMarchToDecemberAndLeavesJanuaryAndFebruary()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        DateOnly january = new(2027, 1, 1);

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = budget.Commit(3, [Amount(water, 2200)], january);

        ItShouldBeCommitted();
        ItShouldPlanMarchToDecember();
        ItShouldPlanNothingForJanuaryAndFebruary();
        ItShouldKeepTheDatedChange();
        ItShouldAnnounceIt();

        void ItShouldBeCommitted() => result.IsSuccess.ShouldBeTrue();

        void ItShouldPlanMarchToDecember() => water.PlannedAmounts
            .Where(p => p.Month >= 3).Select(p => p.Amount.Amount)
            .ShouldAllBe(a => a == 2200m);

        void ItShouldPlanNothingForJanuaryAndFebruary() => water.PlannedAmounts
            .Where(p => p.Month < 3).Select(p => p.Amount.Amount)
            .ShouldAllBe(a => a == 0m);

        void ItShouldKeepTheDatedChange() => water.Changes.ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(c => c.Month.ShouldBe(3), c => c.Amount.Amount.ShouldBe(2200m));

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<PlanCommittedEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(e => e.FromMonth.ShouldBe(3), e => e.LineIds.ShouldBe([water.Id]));
    }

    [Test]
    public void ACommitInTheCurrentMonthPlansFromThereToDecember()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = budget.Commit(5, [Amount(water, 100)], May2027);

        ItShouldWriteMayToDecemberOnly();

        void ItShouldWriteMayToDecemberOnly() => result.Value.ShouldHaveSingleItem().Months
            .Select(m => m.Month).ShouldBe([5, 6, 7, 8, 9, 10, 11, 12]);
    }

    [Test]
    public void ACommitFromAMonthBeforeTheCurrentMonthIsRefusedAndChangesNothing()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.ClearDomainEvents();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = budget.Commit(4, [Amount(water, 100)], May2027);

        ItShouldBeRefused();
        ItShouldChangeNothing();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CommitMonthFrozenError>().Code.ShouldBe("Budget.CommitMonthFrozen");

        void ItShouldChangeNothing() => budget.ShouldSatisfyAllConditions(
            b => water.Changes.ShouldBeEmpty(),
            b => water.PlannedAmounts.ShouldBeEmpty(),
            b => b.DomainEvents.ShouldBeEmpty());
    }

    [Test]
    public void ARecalculationNeverWritesAFrozenMonth()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(1, [Amount(water, 1000)], new DateOnly(2027, 1, 1));

        budget.Commit(5, [Amount(water, 1500)], May2027);

        ItShouldKeepTheFrozenMonthsAsTheyWere();
        ItShouldPlanMayOnwardsAtTheNewAmount();

        void ItShouldKeepTheFrozenMonthsAsTheyWere() => Planned(water, 1, 4).ShouldAllBe(a => a == 1000m);

        void ItShouldPlanMayOnwardsAtTheNewAmount() => Planned(water, 5, 12).ShouldAllBe(a => a == 1500m);
    }

    [Test]
    public void ChangesStackByMonth()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        DateOnly january = new(2027, 1, 1);
        budget.Commit(3, [Amount(water, 100)], january);

        budget.Commit(6, [Amount(water, 300)], january);
        budget.Commit(4, [Amount(water, 200)], january);

        ItShouldPlanEachMonthFromTheLatestChangeStartingAtOrBeforeIt();

        void ItShouldPlanEachMonthFromTheLatestChangeStartingAtOrBeforeIt() => water.PlannedAmounts
            .OrderBy(p => p.Month).Select(p => p.Amount.Amount)
            .ShouldBe([0m, 0m, 100m, 200m, 200m, 300m, 300m, 300m, 300m, 300m, 300m, 300m]);
    }

    [Test]
    public void SavingTheSameLineFromTheSameMonthReplacesThatMonthsChange()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        DateOnly january = new(2027, 1, 1);
        budget.Commit(3, [Amount(water, 100)], january);
        budget.Commit(8, [Amount(water, 900)], january);

        budget.Commit(3, [Amount(water, 150)], january);

        ItShouldHaveOneChangePerMonth();
        ItShouldKeepTheLaterChange();

        void ItShouldHaveOneChangePerMonth() => water.Changes.Select(c => (c.Month, c.Amount.Amount))
            .ShouldBe([(3, 150m), (8, 900m)], ignoreOrder: true);

        void ItShouldKeepTheLaterChange() => Planned(water, 8, 12).ShouldAllBe(a => a == 900m);
    }

    [Test]
    public void AChangeToRandZeroEndsTheLine()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        DateOnly january = new(2027, 1, 1);
        budget.Commit(1, [Amount(water, 500)], january);

        budget.Commit(7, [Amount(water, 0)], january);

        ItShouldPlanTheAmountUntilJuneAndNothingAfter();

        void ItShouldPlanTheAmountUntilJuneAndNothingAfter() => water.PlannedAmounts
            .OrderBy(p => p.Month).Select(p => p.Amount.Amount)
            .ShouldBe([500m, 500m, 500m, 500m, 500m, 500m, 0m, 0m, 0m, 0m, 0m, 0m]);
    }

    [Test]
    public void AGroupOfLinesIsCommittedFromOneMonthAndMarksTheirCategoriesSetUp()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Category school = budget.AddCategory("School", null).Value;
        Line water = AddLine(budget, home, "Water");
        Line rates = AddLine(budget, home, "Rates");
        AddLine(budget, school, "Fees");

        Result<IReadOnlyList<CommittedLine>, BudgetError> result =
            budget.Commit(2, [Amount(water, 200), Amount(rates, 900)], May2027.AddMonths(-4));

        ItShouldWriteBothLines();
        ItShouldMarkOnlyTheirCategorySetUp();

        void ItShouldWriteBothLines() => result.Value.Select(l => l.LineId).ShouldBe([water.Id, rates.Id]);

        void ItShouldMarkOnlyTheirCategorySetUp() => budget.Categories.ToDictionary(c => c.Name, c => c.IsSetUp)
            .ShouldBe(new Dictionary<string, bool> { ["Home"] = true, ["School"] = false });
    }

    [Test]
    public void AnImportThatDoesNotMarkSetUpLeavesTheCategoryNotSetUp()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result =
            budget.Commit(1, [Amount(water, 100)], new DateOnly(2027, 1, 1), markSetUp: false);

        ItShouldWriteTheAmount();
        ItShouldLeaveTheCategoryNotSetUp();

        void ItShouldWriteTheAmount() => result.IsSuccess.ShouldBeTrue();

        void ItShouldLeaveTheCategoryNotSetUp() => budget.Categories.ShouldAllBe(c => !c.IsSetUp);
    }

    [Test]
    public void ACategoryStaysSetUpOnceItIs()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(1, [Amount(water, 100)], new DateOnly(2027, 1, 1));

        budget.Commit(1, [], new DateOnly(2027, 1, 1));

        ItShouldStillBeSetUp();

        void ItShouldStillBeSetUp() => budget.Categories.ShouldAllBe(c => c.IsSetUp);
    }

    [Test]
    public void ACategoryStaysSetUpWhenItGainsALineLater()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(1, [Amount(water, 100)], new DateOnly(2027, 1, 1));
        Category home = budget.Categories.Single();

        AddLine(budget, home, "Rates");

        ItShouldStillBeSetUp();

        void ItShouldStillBeSetUp() => home.IsSetUp.ShouldBeTrue();
    }

    [Test]
    public void ARefusedCommitDoesNotMarkTheCategorySetUp()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = budget.Commit(4, [Amount(water, 100)], May2027);

        ItShouldBeRefused();
        ItShouldNotBeSetUp();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CommitMonthFrozenError>();

        void ItShouldNotBeSetUp() => budget.Categories.Single().IsSetUp.ShouldBeFalse();
    }

    [Test]
    public void AMonthOutsideTheYearIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> thirteen = budget.Commit(13, [Amount(water, 1)], May2027);
        Result<IReadOnlyList<CommittedLine>, BudgetError> zero = budget.Commit(0, [Amount(water, 1)], May2027);

        ItShouldRefuseBoth();

        void ItShouldRefuseBoth() => new[] { thirteen, zero }.ShouldAllBe(r => r.Error is InvalidMonthError);
    }

    [Test]
    public void ALineTheBudgetDoesNotHaveIsRefusedAndNothingIsWritten()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result =
            budget.Commit(5, [Amount(water, 100), new LineAmount(LineId.NewId(), Money.Zero("ZAR"))], May2027);

        ItShouldBeRefused();
        ItShouldHaveWrittenNothingForTheLineThatExists();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<LineNotFoundError>();

        void ItShouldHaveWrittenNothingForTheLineThatExists() => water.Changes.ShouldBeEmpty();
    }

    [Test]
    public void ANegativeAmountOrARepeatedLineIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> negative = budget.Commit(5, [Amount(water, -1)], May2027);
        Result<IReadOnlyList<CommittedLine>, BudgetError> repeated =
            budget.Commit(5, [Amount(water, 1), Amount(water, 2)], May2027);

        ItShouldRefuseBoth();

        void ItShouldRefuseBoth() => new[] { negative, repeated }.ShouldAllBe(r => r.Error is InvalidCommitError);
    }

    [Test]
    public void AnAmountAboveTheStoredMaximumIsRefusedAndNothingChanges()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result =
            budget.Commit(5, [Amount(water, 1e20m)], May2027);
        Result<IReadOnlyList<CommittedLine>, BudgetError> atTheMaximum =
            budget.Commit(5, [Amount(water, Money.MaxStoredAmount)], May2027);

        ItShouldRefuseTheAmountAboveTheMaximum();
        ItShouldAcceptTheMaximumItself();

        void ItShouldRefuseTheAmountAboveTheMaximum() => result.Error.ShouldBeOfType<InvalidCommitError>();

        void ItShouldAcceptTheMaximumItself() => atTheMaximum.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ABudgetOfAnEarlierYearCanNotBeCommittedTo()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = budget.Commit(12, [Amount(water, 1)], new DateOnly(2028, 1, 1));

        ItShouldBeRefused();

        void ItShouldBeRefused() => result.Error.ShouldBeOfType<CommitMonthFrozenError>();
    }

    [Test]
    public void ABudgetOfALaterYearIsOpenFromJanuary()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<IReadOnlyList<CommittedLine>, BudgetError> result = budget.Commit(1, [Amount(water, 70)], new DateOnly(2026, 11, 1));

        ItShouldPlanTheWholeYear();

        void ItShouldPlanTheWholeYear() => result.Value.ShouldHaveSingleItem().Months.Count.ShouldBe(12);
    }

    [Test]
    public void TheBaselineIsTheLatestChangeStartingAtOrBeforeTheMonthOrZero()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(4, [Amount(water, 40)], new DateOnly(2027, 1, 1));
        budget.Commit(9, [Amount(water, 90)], new DateOnly(2027, 1, 1));

        decimal[] baselines = [.. new[] { 3, 4, 8, 9, 12 }.Select(m => PlanCalculator.BaselineFor(water.Changes, m).Amount)];

        ItShouldStartAtTheChangesMonth();

        void ItShouldStartAtTheChangesMonth() => baselines.ShouldBe([0m, 40m, 40m, 90m, 90m]);
    }

    private static decimal[] Planned(Line line, int from, int to) =>
        [.. line.PlannedAmounts.Where(p => p.Month >= from && p.Month <= to).Select(p => p.Amount.Amount)];

    private static LineAmount Amount(Line line, decimal amount) =>
        new(line.Id, Money.Create(amount, "ZAR").Value);

    private static (BudgetAggregate Budget, Line Line) BudgetWithLine()
    {
        BudgetAggregate budget = NewBudget();
        Category home = budget.AddCategory("Home", null).Value;
        Line line = AddLine(budget, home, "Water");
        budget.ClearDomainEvents();
        return (budget, line);
    }

    private static Line AddLine(BudgetAggregate budget, Category category, string name) => budget.AddLine(
        new NewLine(
            category.Id,
            name,
            LineDirection.Expense,
            LineType.Fixed,
            [new Payer(Wilma, 100)],
            Beneficiary.Household),
        new HashSet<UserId> { Wilma },
        new HashSet<BeneficiaryTagId>()).Value;

    private static BudgetAggregate NewBudget() => BudgetAggregate.Create(2027).Value;
}
