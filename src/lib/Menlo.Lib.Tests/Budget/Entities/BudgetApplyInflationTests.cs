using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// Budgets that were made with one inflation and get another. 2027 is copied to 2028 in January 2027, and 2028 to 2029
/// where a test needs both.
/// </summary>
public sealed class BudgetApplyInflationTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly IReadOnlySet<UserId> Members = new HashSet<UserId> { Anna };
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly January2028 = new(2028, 1, 1);
    private static readonly DateOnly March2028 = new(2028, 3, 1);

    [Test]
    public void ACorrectionPlansTheExamplesAgainFromTheAmountsBeforeTheRise()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line groceries = AddLine(budget, home, "Groceries", 6000m);
        Line electricity = AddLine(budget, home, "Electricity", 2000m);
        Line service = AddLine(budget, home, "Car service", null, LineType.Event);
        budget.AddSeasonalVariation(electricity.Id, [6, 7], 25m, null, January2027);
        budget.SetEventAmount(service.Id, 3, Rand(4000m), January2027);
        budget.SetEventAmount(service.Id, 9, Rand(2500m), January2027);
        BudgetAggregate next = Copy(budget, 5m, groceries, electricity, service);

        AppliedInflation applied = next.ApplyInflation(4.5m, January2027);

        PlanOf(next, "Groceries").ShouldBe(Enumerable.Repeat(6270m, 12));
        PlanOf(next, "Electricity").ShouldBe([2090, 2090, 2090, 2090, 2090, 2612.5m, 2612.5m, 2090, 2090, 2090, 2090, 2090]);
        PlanOf(next, "Car service").ShouldBe([0, 0, 4180, 0, 0, 0, 0, 0, 2612.5m, 0, 0, 0]);
        applied.ShouldSatisfyAllConditions(
            a => a.Year.ShouldBe(2028),
            a => a.LinesChanged.ShouldBe(3),
            a => a.Difference.ShouldBe(Rand(-(30m * 12) - (10m * 10) - (12.5m * 2) - 32.5m)));
        next.DomainEvents.OfType<InflationAppliedEvent>().ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.Percent.ShouldBe(4.5m),
            e => e.LineIds.Count.ShouldBe(3));
    }

    [Test]
    public void AFrozenMonthKeepsWhatItPlanned()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line groceries = AddLine(budget, home, "Groceries", 6000m);
        Line service = AddLine(budget, home, "Car service", null, LineType.Event);
        budget.SetEventAmount(service.Id, 1, Rand(4000m), January2027);
        budget.SetEventAmount(service.Id, 9, Rand(2500m), January2027);
        BudgetAggregate next = Copy(budget, 5m, groceries, service);

        AppliedInflation applied = next.ApplyInflation(4.5m, March2028);

        PlanOf(next, "Groceries").ShouldBe([6300, 6300, .. Enumerable.Repeat(6270m, 10)]);
        PlanOf(next, "Car service").ShouldBe([4200, 0, 0, 0, 0, 0, 0, 0, 2612.5m, 0, 0, 0]);
        applied.Difference.ShouldBe(Rand(-312.5m));
    }

    [Test]
    public void AYearThatIsOverStays()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate next = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));

        next.ApplyInflation(4.5m, new DateOnly(2029, 1, 1)).LinesChanged.ShouldBe(0);

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 6300m);
        LineOf(next, "Groceries").Changes.Single().Rise!.Percent.ShouldBe(5m);
    }

    [Test]
    public void AnAmountTypedFromMayAndAnOverrideStay()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate next = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));
        Line copy = LineOf(next, "Groceries");
        next.Commit(5, [new LineAmount(copy.Id, Rand(7000m))], January2028);
        next.Override(copy.Id, 2, Rand(1m), January2028);

        next.ApplyInflation(4.5m, January2028);

        PlanOf(next, "Groceries").ShouldBe([6270, 1, 6270, 6270, .. Enumerable.Repeat(7000m, 8)]);
    }

    [Test]
    public void AnAmountTypedFromJanuaryIsntChanged()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate next = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));
        next.Commit(1, [new LineAmount(LineOf(next, "Groceries").Id, Rand(6500m))], January2028);
        next.ClearDomainEvents();

        next.ApplyInflation(4.5m, January2028).LinesChanged.ShouldBe(0);

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 6500m);
        next.DomainEvents.ShouldBeEmpty();
    }

    [Test]
    public void TwoCorrectionsGiveTheSameAsOne()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate next = Copy(budget, 5m, AddLine(budget, home, "Groceries", 333.33m));

        next.ApplyInflation(7.77m, January2028);
        next.ApplyInflation(4.5m, January2028);

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 348.33m);
        next.ApplyInflation(4.5m, January2028).LinesChanged.ShouldBe(0);
    }

    [Test]
    public void WithoutAFigureTheLinesGoBackToTheAmountBeforeTheRiseAndCanBeRaisedAgain()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate next = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));

        next.ApplyInflation(null, January2028).Difference.ShouldBe(Rand(-3600m));
        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 6000m);

        next.ApplyInflation(4.5m, January2028).Difference.ShouldBe(Rand(3240m));
        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 6270m);
    }

    [Test]
    public void OnlyTheLinesThatFollowedAtYearCopyAreRaised()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line groceries = AddLine(budget, home, "Groceries", 6000m);
        AddLine(budget, home, "Haircut", 200m);
        BudgetAggregate next = Copy(budget, null, groceries);
        next.FollowInflation(LineOf(next, "Groceries").Id, false);
        next.FollowInflation(LineOf(next, "Haircut").Id, true);

        next.ApplyInflation(5m, January2028).LinesChanged.ShouldBe(1);

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 6300m);
        PlanOf(next, "Haircut").ShouldAllBe(amount => amount == 200m);
    }

    [Test]
    public void ALineThatFollowsARaisedLineIsPlannedAfterIt()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line share = AddLine(budget, home, "Church", 0m);
        Line rent = AddLine(budget, home, "Rent received", 10000m, direction: LineDirection.Income);
        budget.SetPercentage(share.Id, Percentage.Create(10m, PercentageBase.OfLine(rent.Id)).Value, January2027).IsSuccess.ShouldBeTrue();
        BudgetAggregate next = Copy(budget, 5m, rent);

        AppliedInflation applied = next.ApplyInflation(4m, January2028);

        PlanOf(next, "Church").ShouldAllBe(amount => amount == 1040m);
        applied.LinesChanged.ShouldBe(2);
        applied.Difference.ShouldBe(Rand((100m - 10m) * 12));
    }

    [Test]
    public void NextYearStartsFromTheCorrectedDecember()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line groceries = AddLine(budget, home, "Groceries", 6000m);
        Line service = AddLine(budget, home, "Car service", null, LineType.Event);
        budget.SetEventAmount(service.Id, 2, Rand(4000m), January2027);
        BudgetAggregate thisYear = Copy(budget, 5m, groceries, service);
        BudgetAggregate next = CopyAgain(thisYear, 6m);

        AppliedInflation applied = thisYear.ApplyInflation(4.5m, March2028);
        AppliedInflation passedOn = next.ApplyInflation(6m, March2028, applied);

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 6646.2m);
        PlanOf(next, "Car service")[1].ShouldBe(4430.8m);
        passedOn.LinesChanged.ShouldBe(2);
        BudgetAggregate copiedNow = CopyAgain(thisYear, 6m);
        PlanOf(next, "Groceries").ShouldBe(PlanOf(copiedNow, "Groceries"));
        PlanOf(next, "Car service").ShouldBe(PlanOf(copiedNow, "Car service"));
    }

    [Test]
    public void AnAmountTypedAfterTheCopyIsntPassedOnButTheCorrectionIs()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate thisYear = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));
        BudgetAggregate next = CopyAgain(thisYear, 6m);
        thisYear.Commit(5, [new LineAmount(LineOf(thisYear, "Groceries").Id, Rand(9000m))], January2028);

        next.ApplyInflation(6m, January2028, thisYear.ApplyInflation(4.5m, January2028));

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 6646.2m);
    }

    [Test]
    public void AnAmountTypedBeforeTheCopyIsStillWhatNextYearStartsFrom()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate thisYear = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));
        thisYear.Commit(5, [new LineAmount(LineOf(thisYear, "Groceries").Id, Rand(9000m))], January2028);
        BudgetAggregate next = CopyAgain(thisYear, 6m);

        next.ApplyInflation(6m, January2028, thisYear.ApplyInflation(4.5m, January2028)).LinesChanged.ShouldBe(0);

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 9540m);
    }

    [Test]
    public void AnAmountTypedInNextYearStays()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate thisYear = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));
        BudgetAggregate next = CopyAgain(thisYear, 6m);
        next.Commit(1, [new LineAmount(LineOf(next, "Groceries").Id, Rand(8000m))], January2028);

        next.ApplyInflation(6m, January2028, thisYear.ApplyInflation(4.5m, January2028)).LinesChanged.ShouldBe(0);

        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 8000m);
    }

    [Test]
    public void ATriggerFoldedInAtTheCopyIsAppliedAgainAndCanStillBePutBack()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        BudgetAggregate thisYear = Copy(budget, 5m, AddLine(budget, home, "Groceries", 6000m));
        Trigger baby = thisYear.AddTrigger("Baby", 4, January2028).Value;
        thisYear.AddConditionalChange(LineOf(thisYear, "Groceries").Id, baby.Id, 10m, null, January2028).IsSuccess.ShouldBeTrue();
        BudgetAggregate next = thisYear.CopyToNextYear([new TriggerChoice(baby.Id, true)], January2028, inflation: 6m).Value;
        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 7345.8m);

        next.ApplyInflation(6m, January2028, thisYear.ApplyInflation(4.5m, January2028));
        PlanOf(next, "Groceries").ShouldAllBe(amount => amount == 7310.82m);

        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, January2028).IsSuccess.ShouldBeTrue();
        PlanOf(next, "Groceries").ShouldBe([6646.2m, 6646.2m, 6646.2m, .. Enumerable.Repeat(7310.82m, 9)]);
    }

    private static BudgetAggregate Copy(BudgetAggregate budget, decimal? inflation, params Line[] follow) =>
        budget.CopyToNextYear(currentMonth: January2027, inflation: inflation, inflationLines: [.. follow.Select(line => line.Id)]).Value;

    private static BudgetAggregate CopyAgain(BudgetAggregate budget, decimal? inflation) =>
        budget.CopyToNextYear(currentMonth: January2028, inflation: inflation).Value;

    private static Line LineOf(BudgetAggregate budget, string name) => budget.Lines.Single(line => line.Name == name);

    private static decimal[] PlanOf(BudgetAggregate budget, string name) =>
        [.. LineOf(budget, name).PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)];

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static BudgetAggregate NewBudget(out Category home)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        home = budget.AddCategory("Home", null).Value;
        return budget;
    }

    private static Line AddLine(
        BudgetAggregate budget,
        Category category,
        string name,
        decimal? amount,
        LineType type = LineType.Fixed,
        LineDirection direction = LineDirection.Expense)
    {
        Line line = budget.AddLine(
            new NewLine(category.Id, name, direction, type, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>()).Value;
        if (amount is { } rand)
        {
            budget.Commit(1, [new LineAmount(line.Id, Rand(rand))], January2027).IsSuccess.ShouldBeTrue();
        }

        return line;
    }
}
