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
/// Lines that follow inflation, and how year copy raises them. This year is 2027 with the current month January, so all of
/// it and next year are open.
/// </summary>
public sealed class BudgetInflationTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly IReadOnlySet<UserId> Members = new HashSet<UserId> { Anna };
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly January2028 = new(2028, 1, 1);

    [Test]
    public void ALineThatFollowsInflationGoesUpInJanuaryInEveryMonth()
    {
        (BudgetAggregate budget, Line groceries) = Following(6000m);

        Line copy = Copy(budget, 5m).Lines.Single();

        PlanOf(copy).ShouldBe(Enumerable.Repeat(6300m, 12));
        copy.FollowsInflation.ShouldBeTrue();
        copy.CopiedFromLineId.ShouldBe(groceries.Id);
        DatedChange january = copy.Changes.ShouldHaveSingleItem();
        january.Month.ShouldBe(1);
        january.Rise.ShouldNotBeNull().ShouldSatisfyAllConditions(
            r => r.From.ShouldBe(Rand(6000m)),
            r => r.Percent.ShouldBe(5m),
            r => r.Raised.ShouldBe(Rand(6300m)));
    }

    [Test]
    public void EachAmountOfAnEventLineGoesUpInItsOwnMonth()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line service = AddLine(budget, home, "Car service", LineType.Event);
        budget.SetEventAmount(service.Id, 3, Rand(4000m), January2027);
        budget.SetEventAmount(service.Id, 9, Rand(2500m), January2027);
        budget.FollowInflation(service.Id, true);

        Line copy = Copy(budget, 5m).Lines.Single();

        PlanOf(copy).ShouldBe([0, 0, 4200, 0, 0, 0, 0, 0, 2625, 0, 0, 0]);
        copy.EventAmounts.OrderBy(e => e.Month).Select(e => (e.Month, e.Rise!.From.Amount, e.Rise.Percent))
            .ShouldBe([(3, 4000m, 5m), (9, 2500m, 5m)]);
    }

    [Test]
    public void ASeasonalPercentageGrowsWithTheLine()
    {
        (BudgetAggregate budget, Line electricity) = Following(2000m);
        budget.AddSeasonalVariation(electricity.Id, [6, 7], 25m, null, January2027);

        PlanOf(Copy(budget, 5m).Lines.Single())
            .ShouldBe([2100, 2100, 2100, 2100, 2100, 2625, 2625, 2100, 2100, 2100, 2100, 2100]);
    }

    [Test]
    public void ASeasonalAmountInRandStaysTheSame()
    {
        (BudgetAggregate budget, Line electricity) = Following(2000m);
        budget.AddSeasonalVariation(electricity.Id, [6, 7], null, Rand(500m), January2027);

        PlanOf(Copy(budget, 5m).Lines.Single())
            .ShouldBe([2100, 2100, 2100, 2100, 2100, 2600, 2600, 2100, 2100, 2100, 2100, 2100]);
    }

    [Test]
    [Arguments("6000", "-0.5", "5970")]
    [Arguments("6000", "0", "6000")]
    [Arguments("6000", "-100", "0")]
    [Arguments("100.10", "5", "105.11")]
    [Arguments("99.99", "4.35", "104.34")]
    [Arguments("0", "5", "0")]
    public void TheRiseIsToTheCentAndNeverBelowZero(string from, string inflation, string raised)
    {
        (BudgetAggregate budget, _) = Following(Decimal(from));

        Line copy = Copy(budget, Decimal(inflation)).Lines.Single();

        PlanOf(copy).ShouldAllBe(amount => amount == Decimal(raised));
        copy.Changes.Single().Rise.ShouldNotBeNull().Percent.ShouldBe(Decimal(inflation));
    }

    [Test]
    public void WithoutAFigureTheLineIsCopiedAsItIsAndRemembersThatItFollowed()
    {
        (BudgetAggregate budget, _) = Following(6000m);

        Line copy = Copy(budget, null).Lines.Single();

        PlanOf(copy).ShouldAllBe(amount => amount == 6000m);
        copy.FollowsInflation.ShouldBeTrue();
        copy.Changes.Single().Rise.ShouldNotBeNull().ShouldSatisfyAllConditions(
            r => r.Percent.ShouldBeNull(),
            r => r.From.ShouldBe(Rand(6000m)));
    }

    [Test]
    public void ALineThatDoesNotFollowIsCopiedAsItWas()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line insurance = AddLine(budget, home, "Insurance");
        budget.Commit(1, [new LineAmount(insurance.Id, Rand(1200m))], January2027);
        budget.AddYearlyChange(insurance.Id, 7, 6m, null, January2027);

        Line copy = Copy(budget, 5m).Lines.Single();

        copy.FollowsInflation.ShouldBeFalse();
        copy.Changes.Single().ShouldSatisfyAllConditions(c => c.Amount.ShouldBe(Rand(1272m)), c => c.Rise.ShouldBeNull());
        copy.YearlyChanges.ShouldHaveSingleItem().Percent.ShouldBe(6m);
        PlanOf(copy).ShouldBe([1272, 1272, 1272, 1272, 1272, 1272, 1348.32m, 1348.32m, 1348.32m, 1348.32m, 1348.32m, 1348.32m]);
    }

    [Test]
    public void AnAmountTypedFromAMonthTakesThePlaceOfTheRaisedOneFromThere()
    {
        (BudgetAggregate budget, _) = Following(6000m);
        BudgetAggregate next = Copy(budget, 5m);
        Line copy = next.Lines.Single();

        next.Commit(5, [new LineAmount(copy.Id, Rand(7000m))], January2028);

        PlanOf(copy).ShouldBe([6300, 6300, 6300, 6300, 7000, 7000, 7000, 7000, 7000, 7000, 7000, 7000]);
        copy.Changes.Single(c => c.Month == 1).Rise.ShouldNotBeNull();
        copy.Changes.Single(c => c.Month == 5).Rise.ShouldBeNull();
    }

    [Test]
    public void AnAmountTypedFromJanuaryLeavesNoRise()
    {
        (BudgetAggregate budget, _) = Following(6000m);
        BudgetAggregate next = Copy(budget, 5m);
        Line copy = next.Lines.Single();

        next.Commit(1, [new LineAmount(copy.Id, Rand(6200m))], January2028);

        PlanOf(copy).ShouldAllBe(amount => amount == 6200m);
        copy.Changes.Single().Rise.ShouldBeNull();
    }

    [Test]
    public void SavingTheSameAmountAgainKeepsTheRise()
    {
        (BudgetAggregate budget, _) = Following(6000m);
        BudgetAggregate next = Copy(budget, 5m);
        Line copy = next.Lines.Single();

        next.Commit(1, [new LineAmount(copy.Id, Rand(6300m))], January2028);

        copy.Changes.Single().Rise.ShouldNotBeNull().From.ShouldBe(Rand(6000m));
    }

    [Test]
    public void AnAmountTypedOverAnEventAmountLeavesNoRiseOnThatMonthOnly()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line service = AddLine(budget, home, "Car service", LineType.Event);
        budget.SetEventAmount(service.Id, 3, Rand(4000m), January2027);
        budget.SetEventAmount(service.Id, 9, Rand(2500m), January2027);
        budget.FollowInflation(service.Id, true);
        BudgetAggregate next = Copy(budget, 5m);
        Line copy = next.Lines.Single();

        next.SetEventAmount(copy.Id, 3, Rand(5000m), January2028);

        copy.EventAmounts.Single(e => e.Month == 3).Rise.ShouldBeNull();
        copy.EventAmounts.Single(e => e.Month == 9).Rise.ShouldNotBeNull();
    }

    [Test]
    public void ATriggerThatHappenedIsFoldedInBeforeTheRiseAndCanBePutBack()
    {
        (BudgetAggregate budget, Line rates) = Following(1000m);
        Trigger school = budget.AddTrigger("New school", 8, January2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, null, Rand(200m), January2027);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], January2027, inflation: 5m).Value;
        Line copy = next.Lines.Single();
        PlanOf(copy).ShouldAllBe(amount => amount == 1260m);
        copy.Changes.Single().Rise!.From.ShouldBe(Rand(1200m));

        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, January2027).IsSuccess.ShouldBeTrue();

        copy.Changes.Single().Rise.ShouldNotBeNull().ShouldSatisfyAllConditions(
            r => r.From.ShouldBe(Rand(1000m)),
            r => r.Percent.ShouldBe(5m));
        PlanOf(copy).ShouldBe([1050, 1050, 1050, 1050, 1050, 1050, 1050, 1250, 1250, 1250, 1250, 1250]);
    }

    [Test]
    public void PuttingBackOneOfTwoFoldedTriggersKeepsTheOtherBeneathTheRise()
    {
        (BudgetAggregate budget, Line rates) = Following(1000m);
        Trigger school = budget.AddTrigger("New school", 8, January2027).Value;
        Trigger job = budget.AddTrigger("New job", 10, January2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, null, Rand(200m), January2027);
        budget.AddConditionalChange(rates.Id, job.Id, 10m, null, January2027);
        TriggerChoice[] both = [new(school.Id, true), new(job.Id, true)];
        BudgetAggregate next = budget.CopyToNextYear(both, January2027, inflation: 5m).Value;
        Line copy = next.Lines.Single();
        PlanOf(copy).ShouldAllBe(amount => amount == 1386m);

        next.UnfoldTrigger(next.FoldedTriggers.Single(f => f.Name == "New school").Id, January2027);
        copy.Changes.Single().Amount.ShouldBe(Rand(1155m));

        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, January2027);
        copy.Changes.Single().Amount.ShouldBe(Rand(1050m));
        copy.FoldedBase.ShouldBeNull();
    }

    [Test]
    public void PuttingATriggerBackLeavesAnAmountTypedOverTheRise()
    {
        (BudgetAggregate budget, Line rates) = Following(1000m);
        Trigger school = budget.AddTrigger("New school", 8, January2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, null, Rand(200m), January2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], January2027, inflation: 5m).Value;
        Line copy = next.Lines.Single();

        // The amount before the rise, typed by hand: it isn't what year copy wrote
        next.Commit(1, [new LineAmount(copy.Id, Rand(1200m))], January2027);
        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, January2027);

        copy.Changes.Single().ShouldSatisfyAllConditions(c => c.Amount.ShouldBe(Rand(1200m)), c => c.Rise.ShouldBeNull());
    }

    [Test]
    public void PuttingATriggerBackOnALineCopiedWithoutAFigureUsesTheAmountItself()
    {
        (BudgetAggregate budget, Line rates) = Following(1000m);
        Trigger school = budget.AddTrigger("New school", 8, January2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, null, Rand(200m), January2027);
        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)], January2027).Value;

        next.UnfoldTrigger(next.FoldedTriggers.Single().Id, January2027);

        next.Lines.Single().Changes.Single().Amount.ShouldBe(Rand(1000m));
    }

    [Test]
    public void AChangeOnATriggerStillExpectedComesOnTopOfTheRise()
    {
        (BudgetAggregate budget, Line rates) = Following(1000m);
        Trigger school = budget.AddTrigger("New school", 8, January2027).Value;
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, January2027);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, false)], January2027, inflation: 5m).Value;

        PlanOf(next.Lines.Single()).ShouldBe([1050, 1050, 1050, 1050, 1050, 1050, 1050, 1155, 1155, 1155, 1155, 1155]);
    }

    [Test]
    public void ItsOwnYearlyChangesStayBehindUntilItStopsFollowing()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line rent = AddLine(budget, home, "Rent");
        budget.Commit(1, [new LineAmount(rent.Id, Rand(1000m))], January2027);
        budget.AddYearlyChange(rent.Id, 7, 10m, null, January2027);
        budget.FollowInflation(rent.Id, true);

        Line following = Copy(budget, 5m).Lines.Single();

        following.YearlyChanges.ShouldBeEmpty();
        PlanOf(following).ShouldAllBe(amount => amount == 1155m);
        rent.YearlyChanges.ShouldHaveSingleItem();

        budget.FollowInflation(rent.Id, false);
        Line own = Copy(budget, 5m).Lines.Single();

        own.YearlyChanges.ShouldHaveSingleItem().Percent.ShouldBe(10m);
        PlanOf(own).ShouldBe([1100, 1100, 1100, 1100, 1100, 1100, 1210, 1210, 1210, 1210, 1210, 1210]);
    }

    [Test]
    public void TurningItOnChangesNoAmountOfThisYear()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line groceries = AddLine(budget, home, "Groceries");
        budget.Commit(1, [new LineAmount(groceries.Id, Rand(6000m))], January2027);
        budget.ClearDomainEvents();

        budget.FollowInflation(groceries.Id, true).IsSuccess.ShouldBeTrue();
        budget.FollowInflation(groceries.Id, true);

        PlanOf(groceries).ShouldAllBe(amount => amount == 6000m);
        budget.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<LineInflationChangedEvent>().ShouldSatisfyAllConditions(
            e => e.BudgetId.ShouldBe(budget.Id),
            e => e.LineId.ShouldBe(groceries.Id),
            e => e.Follows.ShouldBeTrue());
    }

    [Test]
    public void TheChecklistsChoiceIsKeptOnThisYearsLinesAndNextYears()
    {
        (BudgetAggregate budget, Line groceries) = Following(6000m);
        Line insurance = AddLine(budget, budget.Categories.Single(), "Insurance");
        budget.Commit(1, [new LineAmount(insurance.Id, Rand(1200m))], January2027);

        BudgetAggregate next = budget.CopyToNextYear(inflation: 5m, inflationLines: [insurance.Id]).Value;

        groceries.FollowsInflation.ShouldBeFalse();
        insurance.FollowsInflation.ShouldBeTrue();
        next.Lines.Select(l => (l.Name, l.FollowsInflation, PlanOf(l)[0]))
            .ShouldBe([("Groceries", false, 6000m), ("Insurance", true, 1260m)], ignoreOrder: true);
    }

    [Test]
    public void ASecondCopyStartsFromTheRaisedAmount()
    {
        (BudgetAggregate budget, _) = Following(6000m);

        BudgetAggregate next = Copy(budget, 5m);
        Line second = next.CopyToNextYear(inflation: 10m).Value.Lines.Single();

        second.FollowsInflation.ShouldBeTrue();
        second.Changes.Single().Rise!.From.ShouldBe(Rand(6300m));
        PlanOf(second).ShouldAllBe(amount => amount == 6930m);
    }

    [Test]
    public void APercentageLineCannotFollow()
    {
        (BudgetAggregate budget, Line salary) = Following(6000m);
        Line tithe = AddLine(budget, budget.Categories.Single(), "Tithe");
        budget.SetPercentage(tithe.Id, Percentage.Create(10m, PercentageBase.OfLine(salary.Id)).Value, January2027).IsSuccess.ShouldBeTrue();

        ItShouldBeRefused(budget, tithe);
    }

    [Test]
    public void ANetPayCannotFollow()
    {
        BudgetAggregate budget = NewBudget(out Category home);
        budget.AddPayslip("Main job", Anna, Members).IsSuccess.ShouldBeTrue();

        ItShouldBeRefused(budget, budget.Lines.Single());
    }

    [Test]
    public void AnUnknownLineIsRefused()
    {
        BudgetAggregate budget = NewBudget(out _);

        budget.FollowInflation(LineId.NewId(), true).Error.ShouldBeOfType<LineNotFoundError>();
        budget.CopyToNextYear(inflationLines: [LineId.NewId()]).Error.ShouldBeOfType<LineNotFoundError>();
    }

    [Test]
    public void ALineThatStartsBeingWorkedOutStopsFollowing()
    {
        (BudgetAggregate budget, Line groceries) = Following(6000m);
        Line salary = AddLine(budget, budget.Categories.Single(), "Salary");

        budget.SetPercentage(groceries.Id, Percentage.Create(10m, PercentageBase.OfLine(salary.Id)).Value, January2027).IsSuccess.ShouldBeTrue();

        groceries.FollowsInflation.ShouldBeFalse();
    }

    [Test]
    public void AYearlyChangeStopsTheLineFollowing()
    {
        (BudgetAggregate budget, Line groceries) = Following(6000m);

        budget.AddYearlyChange(groceries.Id, 7, 10m, null, January2027).IsSuccess.ShouldBeTrue();

        groceries.FollowsInflation.ShouldBeFalse();
    }

    [Test]
    public void ARefusedYearlyChangeLeavesTheLineFollowing()
    {
        (BudgetAggregate budget, Line groceries) = Following(6000m);

        budget.AddYearlyChange(groceries.Id, 13, 10m, null, January2027).IsFailure.ShouldBeTrue();

        groceries.FollowsInflation.ShouldBeTrue();
    }

    [Test]
    public void AYearlyChangeInAProposalStopsTheLineFollowingOnceItIsCommitted()
    {
        (BudgetAggregate budget, Line groceries) = Following(6000m);
        Proposal ideas = budget.CreateProposal("Ideas").Value;
        budget.StageYearlyChange(ideas.Id, groceries.Id, 7, 10m, null, January2027).IsSuccess.ShouldBeTrue();
        groceries.FollowsInflation.ShouldBeTrue();

        budget.CommitProposal(ideas.Id, January2027).IsSuccess.ShouldBeTrue();

        groceries.FollowsInflation.ShouldBeFalse();
    }

    [Test]
    public void ThePreviewShowsWhatACopyWouldDo()
    {
        (BudgetAggregate budget, Line groceries) = Following(6000m);
        Category home = budget.Categories.Single();
        Line service = AddLine(budget, home, "Car service", LineType.Event);
        budget.SetEventAmount(service.Id, 3, Rand(4000m), January2027);
        budget.SetEventAmount(service.Id, 9, Rand(2500m), January2027);
        budget.AddPayslip("Main job", Anna, Members);
        Line tithe = AddLine(budget, home, "Tithe");
        budget.SetPercentage(tithe.Id, Percentage.Create(10m, PercentageBase.OfLine(groceries.Id)).Value, January2027);

        budget.PreviewInflation(5m).Select(p => (p.Line.Name, p.Amount.Amount, p.Raised.Amount))
            .ShouldBe([("Groceries", 6000m, 6300m), ("Car service", 6500m, 6825m)]);
        budget.PreviewInflation(null).ShouldAllBe(p => p.Raised == p.Amount);
    }

    private static void ItShouldBeRefused(BudgetAggregate budget, Line line)
    {
        budget.CanFollowInflation(line).ShouldBeFalse();
        budget.FollowInflation(line.Id, true).Error.ShouldBeOfType<LineCannotFollowInflationError>().ShouldSatisfyAllConditions(
            e => e.Code.ShouldBe("Budget.LineCannotFollowInflation"),
            e => e.LineId.ShouldBe(line.Id));
        budget.CopyToNextYear(inflationLines: [line.Id]).Error.ShouldBeOfType<LineCannotFollowInflationError>();
        budget.FollowInflation(line.Id, false).IsSuccess.ShouldBeTrue();
        line.FollowsInflation.ShouldBeFalse();
    }

    private static BudgetAggregate Copy(BudgetAggregate budget, decimal? inflation) =>
        budget.CopyToNextYear(currentMonth: January2027, inflation: inflation).Value;

    private static decimal[] PlanOf(Line line) => [.. line.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)];

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static decimal Decimal(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static (BudgetAggregate Budget, Line Line) Following(decimal amount)
    {
        BudgetAggregate budget = NewBudget(out Category home);
        Line line = AddLine(budget, home, "Groceries");
        budget.Commit(1, [new LineAmount(line.Id, Rand(amount))], January2027);
        budget.FollowInflation(line.Id, true).IsSuccess.ShouldBeTrue();
        return (budget, line);
    }

    private static BudgetAggregate NewBudget(out Category home)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        home = budget.AddCategory("Home", null).Value;
        return budget;
    }

    private static Line AddLine(BudgetAggregate budget, Category category, string name, LineType type = LineType.Fixed) => budget.AddLine(
        new NewLine(category.Id, name, LineDirection.Expense, type, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        new HashSet<BeneficiaryTagId>()).Value;
}
