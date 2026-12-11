using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// The actual under a planned amount: its text, its band and whether the plan is standing in.
/// </summary>
public sealed class BudgetActualCellTests
{
    [Test]
    [Arguments(nameof(VarianceBand.OnPlan), "on-plan", "On plan")]
    [Arguments(nameof(VarianceBand.Better), "better", "Better than planned")]
    [Arguments(nameof(VarianceBand.Worse), "worse", "Worse than planned")]
    [Arguments(nameof(VarianceBand.WellWorse), "well-worse", "Well worse than planned")]
    [Arguments(nameof(VarianceBand.NotKnown), "not-known", "Not known yet")]
    public void EachBandHasItsOwnStyleAndWords(string band, string style, string words)
    {
        BudgetActualCell cell = BudgetActualCell.Of(1850m, VarianceBand.Parse(band), isStandIn: false);

        cell.Band.ShouldBe(style);
        cell.BandLabel.ShouldBe(words);
        cell.Text.ShouldBe("R\u00a01 850.00");
        cell.Label.ShouldBe("Actual");
    }

    [Test]
    public void APlanStandingInIsLabelledAsOne()
    {
        BudgetActualCell cell = BudgetActualCell.Of(300m, VarianceBand.NotKnown, isStandIn: true);

        cell.StandIn.ShouldBe("true");
        cell.Label.ShouldBe("Stand-in");
    }

    [Test]
    public void ALinesCellsFollowItsActualsStandInsAndBandsMonthByMonth()
    {
        decimal?[] actuals = [.. Enumerable.Repeat<decimal?>(100m, 12)];
        actuals[5] = null;
        bool[] standIns = [.. Enumerable.Repeat(true, 12)];
        standIns[0] = false;
        VarianceBand[] bands = [.. Enumerable.Repeat(VarianceBand.NotKnown, 12)];
        bands[0] = VarianceBand.Worse;
        PlanLineDto line = new(Guid.NewGuid(), "Water", LineDirection.Expense, new decimal[12], 0, Actuals: actuals, StandIns: standIns, Bands: bands);

        IReadOnlyList<BudgetActualCell?> cells = BudgetActualCell.For(line).ShouldNotBeNull();

        cells.Count.ShouldBe(12);
        cells[0]!.Band.ShouldBe("worse");
        cells[0]!.IsStandIn.ShouldBeFalse();
        cells[1]!.IsStandIn.ShouldBeTrue();
        cells[5].ShouldBeNull();
    }

    [Test]
    public void ALineWithNoActualsShowsNone()
    {
        PlanLineDto staged = new(Guid.NewGuid(), "Water", LineDirection.Expense, new decimal[12], 0);

        BudgetActualCell.For(staged).ShouldBeNull();
        BudgetLineRow.From(staged, "top").ActualIn(0).ShouldBeNull();
    }
}
