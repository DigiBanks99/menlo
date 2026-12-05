using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Shouldly;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// How variable lines and provisions are judged, and the text beside the colour.
/// </summary>
public sealed class VariableAndProvisionJudgeTests
{
    [Test]
    public void AVariableLineIsJudgedOnItsLastThreeCompletedRecordedMonths()
    {
        // January's R900 over falls out of the window, so only February to April count
        Variable(1000, [1900, 1000, 1000, 1000, null], 5).ShouldBe(new LineJudgement(VarianceBand.OnPlan, null));
    }

    [Test]
    public void AVariableLineOutOfBandSaysHowMuchOverOrUnderForTheWindow()
    {
        Variable(1000, [1000, 1100, 1200, 1150], 4)
            .ShouldBe(new LineJudgement(VarianceBand.Worse, "R450 over, last 3 months"));
        Variable(1000, [1000, 900, 900, 900], 4)
            .ShouldBe(new LineJudgement(VarianceBand.Better, "R300 under, last 3 months"));
    }

    [Test]
    public void OneHeavyMonthOnlyCountsIfItPushesTheWindowOutOfBand()
    {
        Variable(1000, [1000, 1000, 1100], 3).Band.ShouldBe(VarianceBand.OnPlan);
        Variable(1000, [1000, 1000, 1500], 3).Band.ShouldBe(VarianceBand.Worse);
    }

    [Test]
    public void AVariableLineWellWorseIsRed() =>
        Variable(1000, [2000, 2000, 2000], 3).Band.ShouldBe(VarianceBand.WellWorse);

    [Test]
    public void AVariableLineHasFewerMonthsEarlyInTheYearAndNoneInJanuary()
    {
        Variable(1000, [1400], 1).ShouldBe(new LineJudgement(VarianceBand.Worse, "R400 over, last 3 months"));
        Variable(1000, [1400], 0).ShouldBe(LineJudgement.NotKnown);
    }

    [Test]
    public void AVariableLineSkipsStandInsAndCountsACapturedZero()
    {
        Variable(1000, [null, null, null], 3).ShouldBe(LineJudgement.NotKnown);
        Variable(1000, [1000, null, 0m, 1000], 4)
            .ShouldBe(new LineJudgement(VarianceBand.Better, "R1 000 under, last 3 months"));
    }

    [Test]
    public void AnIncomeVariableLineFlipsTheDirection() =>
        JudgeVariable(LineDirection.Income, 10000, [7000, 7000, 7000], 3)
            .ShouldBe(new LineJudgement(VarianceBand.WellWorse, "R9 000 under, last 3 months"));

    [Test]
    public void AVariableLineUnderAnUnsortedSplitIsNotJudged() =>
        VariableAndProvisionJudge.JudgeVariable(LineDirection.Expense, Plan(1000), Recorded([1900]), 1, isUnsorted: true)
            .ShouldBe(LineJudgement.NotKnown);

    [Test]
    public void AProvisionUnderItsAnnualAmountIsGreenWhateverThePace()
    {
        // R12 000 a year, 70% used by June
        decimal?[] recorded = [8400m, null, null, null, null, null, null, null, null, null, null, null];

        Provision(1000, recorded, 6).ShouldBe(new LineJudgement(VarianceBand.OnPlan, "70% used, R3 600 left"));
    }

    [Test]
    public void AProvisionOverItsAnnualAmountSaysHowMuchOverForTheYear()
    {
        decimal?[] recorded = [6000m, 7200m, null, null, null, null, null, null, null, null, null, null];

        Provision(1000, recorded, 3).ShouldBe(new LineJudgement(VarianceBand.Worse, "R1 200 over for the year"));
    }

    [Test]
    public void AProvisionBarelyOverItsAnnualAmountIsStillOnPlan()
    {
        decimal?[] recorded = [12100m, null, null, null, null, null, null, null, null, null, null, null];

        Provision(1000, recorded, 2).ShouldBe(new LineJudgement(VarianceBand.OnPlan, "R100 over for the year"));
    }

    [Test]
    public void AProvisionWellOverItsAnnualAmountIsRed()
    {
        decimal?[] recorded = [16000m, null, null, null, null, null, null, null, null, null, null, null];

        Provision(1000, recorded, 2).Band.ShouldBe(VarianceBand.WellWorse);
    }

    [Test]
    public void AProvisionUnusedAtYearEndIsBlue()
    {
        decimal?[] recorded = [5000m, null, null, null, null, null, null, null, null, null, null, null];

        Provision(1000, recorded, 12).ShouldBe(new LineJudgement(VarianceBand.Better, "42% used, R7 000 left"));
        Provision(1000, recorded, 11).Band.ShouldBe(VarianceBand.OnPlan);
    }

    [Test]
    public void AProvisionWithNothingRecordedOrUnderAnUnsortedSplitIsNotJudged()
    {
        Provision(1000, Recorded([null, null]), 2).ShouldBe(LineJudgement.NotKnown);
        VariableAndProvisionJudge.JudgeProvision(LineDirection.Expense, Plan(1000), Recorded([5000]), 2, isUnsorted: true)
            .ShouldBe(LineJudgement.NotKnown);
    }

    [Test]
    public void AProvisionCountsAnyRecordedMonthIncludingTheCurrentOne()
    {
        decimal?[] recorded = [null, null, 13000m, null, null, null, null, null, null, null, null, null];

        Provision(1000, recorded, 2).Text.ShouldBe("R1 000 over for the year");
    }

    private static LineJudgement Variable(decimal plan, decimal?[] recorded, int completed) =>
        JudgeVariable(LineDirection.Expense, plan, recorded, completed);

    private static LineJudgement JudgeVariable(LineDirection direction, decimal plan, decimal?[] recorded, int completed) =>
        VariableAndProvisionJudge.JudgeVariable(direction, Plan(plan), Recorded(recorded), completed);

    private static LineJudgement Provision(decimal monthlyPlan, decimal?[] recorded, int completed) =>
        VariableAndProvisionJudge.JudgeProvision(LineDirection.Expense, Plan(monthlyPlan), Recorded(recorded), completed);

    private static decimal[] Plan(decimal amount) => [.. Enumerable.Repeat(amount, 12)];

    private static decimal?[] Recorded(decimal?[] months) => [.. months, .. Enumerable.Repeat<decimal?>(null, 12 - months.Length)];
}
