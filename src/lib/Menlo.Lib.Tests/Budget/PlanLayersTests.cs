using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// Which layers shape what a line plans for each month.
/// </summary>
public sealed class PlanLayersTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);

    [Test]
    public void ALineBeforeAnyCommitHasNoLayers()
    {
        (BudgetAggregate _, Line water) = BudgetWithLine(LineType.Fixed);

        IReadOnlyList<PlanLayer> layers = LayersOf(water, 6);

        layers.ShouldBeEmpty();
    }

    [Test]
    public void ACommittedLineReportsItsBaselineFromTheMonthItStartsIn()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine(LineType.Fixed);
        budget.Commit(5, [new LineAmount(water.Id, Rand(1000))], May2027);

        LayersOf(water, 4).ShouldBeEmpty();
        LayersOf(water, 5).ShouldBe([PlanLayer.Baseline]);
        LayersOf(water, 12).ShouldBe([PlanLayer.Baseline]);
    }

    [Test]
    public void AnOverrideIsReportedOnItsMonthOnlyAndRemovingItRemovesTheLayer()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine(LineType.Fixed);
        budget.Commit(5, [new LineAmount(water.Id, Rand(1000))], May2027);
        budget.Override(water.Id, 8, Rand(2500), May2027);

        IReadOnlyList<PlanLayer> overridden = LayersOf(water, 8);
        IReadOnlyList<PlanLayer> neighbour = LayersOf(water, 9);
        budget.RemoveOverride(water.Id, 8, May2027);

        overridden.ShouldBe([PlanLayer.Baseline, PlanLayer.Override]);
        neighbour.ShouldBe([PlanLayer.Baseline]);
        LayersOf(water, 8).ShouldBe([PlanLayer.Baseline]);
    }

    [Test]
    public void AYearlyChangeIsReportedFromItsMonthOnwards()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine(LineType.Fixed);
        budget.Commit(5, [new LineAmount(water.Id, Rand(1000))], May2027);
        budget.AddYearlyChange(water.Id, 8, 10m, null, May2027);

        LayersOf(water, 7).ShouldBe([PlanLayer.Baseline]);
        LayersOf(water, 8).ShouldBe([PlanLayer.Baseline, PlanLayer.YearlyChange]);
    }

    [Test]
    public void AConditionalChangeIsReportedFromItsTriggersMonthOnly()
    {
        (BudgetAggregate budget, Line water) = BudgetWithLine(LineType.Fixed);
        budget.Commit(5, [new LineAmount(water.Id, Rand(1000))], May2027);
        Trigger school = budget.AddTrigger("School starts", 8, May2027).Value;
        budget.AddConditionalChange(water.Id, school.Id, 10m, null, May2027);
        Dictionary<TriggerId, int> months = new() { [school.Id] = 8 };

        LayersOf(water, 7, months).ShouldBe([PlanLayer.Baseline]);
        LayersOf(water, 8, months).ShouldBe([PlanLayer.Baseline, PlanLayer.ConditionalChange]);
        LayersOf(water, 8).ShouldBe([PlanLayer.Baseline]);
    }

    [Test]
    public void AnEventLineNeverReportsAConditionalChangeLayer()
    {
        (BudgetAggregate budget, Line service) = BudgetWithLine(LineType.Event);
        budget.SetEventAmount(service.Id, 9, Rand(100), May2027);

        LayersOf(service, 9).ShouldBe([PlanLayer.Event]);
    }

    [Test]
    public void AnEventLineReportsItsEventLayerOnlyInTheMonthsItHasAnAmount()
    {
        (BudgetAggregate budget, Line service) = BudgetWithLine(LineType.Event);
        budget.SetEventAmount(service.Id, 9, Rand(2400), May2027);
        budget.Override(service.Id, 9, Rand(3000), May2027);

        LayersOf(service, 9).ShouldBe([PlanLayer.Event, PlanLayer.Override]);
        LayersOf(service, 10).ShouldBeEmpty();
    }

    [Test]
    public void ASeasonalVariationIsReportedInItsMonthsOnlyAndRemovingItRemovesTheLayer()
    {
        (BudgetAggregate budget, Line power) = BudgetWithLine(LineType.Fixed);
        budget.Commit(5, [new LineAmount(power.Id, Rand(1000))], May2027);
        SeasonalVariation variation = budget.AddSeasonalVariation(power.Id, [6, 7], 25m, null, May2027).Value;

        IReadOnlyList<PlanLayer> inSeason = LayersOf(power, 6);
        IReadOnlyList<PlanLayer> outOfSeason = LayersOf(power, 9);
        budget.RemoveSeasonalVariation(power.Id, variation.Id, May2027);

        inSeason.ShouldBe([PlanLayer.Baseline, PlanLayer.SeasonalVariation]);
        outOfSeason.ShouldBe([PlanLayer.Baseline]);
        LayersOf(power, 6).ShouldBe([PlanLayer.Baseline]);
    }

    [Test]
    public void AnEventLineNeverReportsABaselineOrASeasonalVariation()
    {
        (BudgetAggregate budget, Line service) = BudgetWithLine(LineType.Event);
        budget.SetEventAmount(service.Id, 6, Rand(100), May2027);

        Enumerable.Range(1, 12)
            .SelectMany(month => LayersOf(service, month))
            .ShouldNotContain(PlanLayer.Baseline);
        Enumerable.Range(1, 12)
            .SelectMany(month => LayersOf(service, month))
            .ShouldNotContain(PlanLayer.SeasonalVariation);
    }

    private static IReadOnlyList<PlanLayer> LayersOf(Line line, int month, IReadOnlyDictionary<TriggerId, int>? triggerMonths = null) => PlanCalculator.LayersFor(
        line.Changes,
        line.YearlyChanges,
        line.ConditionalChanges,
        triggerMonths ?? new Dictionary<TriggerId, int>(),
        line.Overrides,
        line.LineType == LineType.Event ? line.EventAmounts : null,
        month,
        line.SeasonalVariations);

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static (BudgetAggregate Budget, Line Line) BudgetWithLine(LineType type)
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line line = budget.AddLine(
            new NewLine(home.Id, "Line", LineDirection.Expense, type, [new Payer(Wilma, 100)], Beneficiary.Household),
            new HashSet<UserId> { Wilma },
            new HashSet<BeneficiaryTagId>()).Value;
        return (budget, line);
    }
}
