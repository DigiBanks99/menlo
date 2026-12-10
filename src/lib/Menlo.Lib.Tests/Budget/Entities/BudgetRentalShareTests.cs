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
/// Rental shares on an expense line, by dated change, with the current month pinned to May.
/// </summary>
public sealed class BudgetRentalShareTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat, Cottage };

    [Test]
    public void AShareFromAMonthStandsFromThatMonthOnwards()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, Flat, 6, 30m, May2027, Units);

        ItShouldKeepTheShare();
        ItShouldHaveNoShareBeforeIt();
        ItShouldStandFromThatMonthOnwards();
        ItShouldAnnounceIt();

        void ItShouldKeepTheShare() => result.Value.ShouldSatisfyAllConditions(
            s => s.RentalUnitId.ShouldBe(Flat),
            s => s.FromMonth.ShouldBe(6),
            s => s.Percent.ShouldBe(30m),
            _ => water.RentalShares.ShouldHaveSingleItem());

        void ItShouldHaveNoShareBeforeIt() => Enumerable.Range(1, 5).Select(m => water.RentalShareFor(Flat, m, new Dictionary<TriggerId, int>()))
            .ShouldAllBe(percent => percent == 0m);

        void ItShouldStandFromThatMonthOnwards() => Enumerable.Range(6, 7).Select(m => water.RentalShareFor(Flat, m, new Dictionary<TriggerId, int>()))
            .ShouldAllBe(percent => percent == 30m);

        void ItShouldAnnounceIt() => budget.DomainEvents.OfType<LineRentalShareSetEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                e => e.LineId.ShouldBe(water.Id),
                e => e.RentalUnitId.ShouldBe(Flat),
                e => e.FromMonth.ShouldBe(6),
                e => e.Percent.ShouldBe(30m));
    }

    [Test]
    public void ALaterShareReplacesAnEarlierOneFromItsMonth()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetRentalShare(water.Id, Flat, 5, 30m, May2027, Units);

        budget.SetRentalShare(water.Id, Flat, 9, 40m, May2027, Units);

        Enumerable.Range(1, 12).Select(m => water.RentalShareFor(Flat, m, new Dictionary<TriggerId, int>()))
            .ShouldBe([0m, 0m, 0m, 0m, 30m, 30m, 30m, 30m, 40m, 40m, 40m, 40m]);
    }

    [Test]
    public void ASecondShareInTheSameMonthReplacesTheFirst()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetRentalShare(water.Id, Flat, 6, 30m, May2027, Units);

        budget.SetRentalShare(water.Id, Flat, 6, 25m, May2027, Units);

        water.RentalShares.ShouldHaveSingleItem().Percent.ShouldBe(25m);
    }

    [Test]
    public void AShareOfZeroEndsTheShare()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetRentalShare(water.Id, Flat, 5, 30m, May2027, Units);

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, Flat, 10, 0m, May2027, Units);

        result.IsSuccess.ShouldBeTrue();
        Enumerable.Range(1, 12).Select(m => water.RentalShareFor(Flat, m, new Dictionary<TriggerId, int>()))
            .ShouldBe([0m, 0m, 0m, 0m, 30m, 30m, 30m, 30m, 30m, 0m, 0m, 0m]);
    }

    [Test]
    public void TwoRentalUnitsCanShareOneLine()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        budget.SetRentalShare(water.Id, Flat, 5, 30m, May2027, Units);
        budget.SetRentalShare(water.Id, Cottage, 5, 20m, May2027, Units);

        (water.RentalShareFor(Flat, 7, new Dictionary<TriggerId, int>()), water.RentalShareFor(Cottage, 7, new Dictionary<TriggerId, int>())).ShouldBe((30m, 20m));
    }

    [Test]
    public void SharesThatAddUpToAllOfTheLineAreAllowed()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetRentalShare(water.Id, Flat, 5, 60m, May2027, Units);

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, Cottage, 5, 40m, May2027, Units);

        result.IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void SharesThatAddUpToMoreThanAllOfTheLineInAnyMonthAreRefusedAndChangeNothing()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetRentalShare(water.Id, Flat, 5, 60m, May2027, Units);
        budget.SetRentalShare(water.Id, Cottage, 8, 40m, May2027, Units);
        budget.ClearDomainEvents();

        // Raising the flat from June is fine until August, when the cottage's 40 comes in
        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, Flat, 6, 70m, May2027, Units);

        result.Error.ShouldBeOfType<InvalidRentalShareError>();
        water.RentalShares.Count.ShouldBe(2);
        water.RentalShareFor(Flat, 6, new Dictionary<TriggerId, int>()).ShouldBe(60m);
        budget.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    [Arguments(-1)]
    [Arguments(101)]
    public void APercentageOutsideZeroToOneHundredIsRefused(int percent)
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, Flat, 6, percent, May2027, Units);

        result.Error.ShouldBeOfType<InvalidRentalShareError>();
        water.RentalShares.ShouldBeEmpty();
    }

    [Test]
    [Arguments(0)]
    [Arguments(13)]
    public void AMonthThatIsNotAMonthOfTheYearIsRefused(int month)
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, Flat, month, 30m, May2027, Units);

        result.Error.ShouldBeOfType<InvalidMonthError>();
        water.RentalShares.ShouldBeEmpty();
    }

    [Test]
    public void AShareFromAFrozenMonthIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, Flat, 4, 30m, May2027, Units);

        result.Error.ShouldBeOfType<RentalShareMonthFrozenError>().Month.ShouldBe(4);
        water.RentalShares.ShouldBeEmpty();
    }

    [Test]
    public void AShareFromTheCurrentMonthIsAllowed()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();

        budget.SetRentalShare(water.Id, Flat, 5, 30m, May2027, Units).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void AnIncomeLineCannotHaveARentalShare()
    {
        (BudgetAggregate budget, _) = BudgetWithLine();
        Category home = budget.Categories.Single();
        Line salary = budget.AddLine(
            new NewLine(home.Id, "Rent received", LineDirection.Income, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(salary.Id, Flat, 6, 30m, May2027, Units);

        result.Error.ShouldBeOfType<RentalShareNotExpenseError>().LineId.ShouldBe(salary.Id);
        salary.RentalShares.ShouldBeEmpty();
    }

    [Test]
    public void ARentalUnitThatDoesNotExistIsRefused()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        RentalUnitId unknown = RentalUnitId.NewId();

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(water.Id, unknown, 6, 30m, May2027, Units);

        result.Error.ShouldBeOfType<RentalUnitNotFoundError>().RentalUnitId.ShouldBe(unknown);
        water.RentalShares.ShouldBeEmpty();
    }

    [Test]
    public void ALineTheBudgetDoesNotHaveIsRefused()
    {
        (BudgetAggregate budget, _) = BudgetWithLine();
        LineId unknown = LineId.NewId();

        Result<RentalShare, BudgetError> result = budget.SetRentalShare(unknown, Flat, 6, 30m, May2027, Units);

        result.Error.ShouldBeOfType<LineNotFoundError>().LineId.ShouldBe(unknown);
    }

    [Test]
    public void ASharePlansNothingDifferentlyAndLeavesTheLinesAmountsAlone()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.Commit(5, [new LineAmount(water.Id, Money.Create(1000m, "ZAR").Value)], May2027);

        budget.SetRentalShare(water.Id, Flat, 6, 30m, May2027, Units);

        water.PlannedAmounts.Where(p => p.Month >= 5).ShouldAllBe(p => p.Amount.Amount == 1000m);
    }

    [Test]
    public void YearCopyKeepsTheShareEachUnitEndsTheYearWith()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine();
        budget.SetRentalShare(water.Id, Flat, 5, 30m, May2027, Units);
        budget.SetRentalShare(water.Id, Flat, 9, 40m, May2027, Units);
        budget.SetRentalShare(water.Id, Cottage, 5, 20m, May2027, Units);
        budget.SetRentalShare(water.Id, Cottage, 10, 0m, May2027, Units);

        BudgetAggregate next = CopyOf(budget);

        Line copied = next.Lines.Single();
        (copied.RentalShareFor(Flat, 1, new Dictionary<TriggerId, int>()), copied.RentalShareFor(Flat, 12, new Dictionary<TriggerId, int>()), copied.RentalShareFor(Cottage, 1, new Dictionary<TriggerId, int>())).ShouldBe((40m, 40m, 0m));
        copied.RentalShares.ShouldHaveSingleItem();
    }

    private static BudgetAggregate CopyOf(BudgetAggregate budget) => budget.CopyToNextYear().Value;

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
