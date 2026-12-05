using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Shouldly;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// How fixed and event lines are judged year to date, and the text beside the colour.
/// </summary>
public sealed class FixedAndEventJudgeTests
{
    [Test]
    public void AFixedLineOnPlanToDateSaysNothing()
    {
        LineJudgement judgement = Fixed(LineDirection.Expense, plan: 1000, recorded: [1000, 1020, 990, null], completed: 4);

        judgement.ShouldBe(new LineJudgement(VarianceBand.OnPlan, null));
    }

    [Test]
    public void AFixedLineOffToDateSaysHowMuchOverOrUnder()
    {
        Fixed(LineDirection.Expense, 1000, [1000, 1270, 1000], 3)
            .ShouldBe(new LineJudgement(VarianceBand.Worse, "R270 over to date"));
        Fixed(LineDirection.Expense, 1000, [1000, 700, 1000], 3)
            .ShouldBe(new LineJudgement(VarianceBand.Better, "R300 under to date"));
        Fixed(LineDirection.Income, 10000, [10000, 8000, 10000], 3)
            .ShouldBe(new LineJudgement(VarianceBand.Worse, "R2 000 under to date"));
    }

    [Test]
    public void ARefundedGlitchNetsBackToGreen()
    {
        Fixed(LineDirection.Expense, 1000, [1000, 1400, 600, 1000], 4).Band.ShouldBe(VarianceBand.OnPlan);
    }

    [Test]
    public void TwoMonthsOffByTheSameAmountSayThePriceMayHaveChanged()
    {
        Fixed(LineDirection.Expense, 1000, [1100, 1130, 1100, null], 4)
            .ShouldBe(new LineJudgement(VarianceBand.Worse, "Price may have changed"));
        Fixed(LineDirection.Expense, 1000, [1100, 1000, 1140], 3)
            .ShouldBe(new LineJudgement(VarianceBand.Worse, "Price may have changed"));
    }

    [Test]
    public void MonthsOffByDifferentAmountsAreNotAPriceChange()
    {
        Fixed(LineDirection.Expense, 1000, [1100, 1300, 1000], 3).Text.ShouldBe("R400 over to date");
    }

    [Test]
    public void OnlyCompletedMonthsCount()
    {
        Fixed(LineDirection.Expense, 1000, [1000, 1000, 1900], completed: 2).ShouldBe(new LineJudgement(VarianceBand.OnPlan, null));
        Fixed(LineDirection.Expense, 1000, [null, null, 1900], completed: 2).ShouldBe(LineJudgement.NotKnown);
    }

    [Test]
    public void StandInMonthsAreSkippedButACapturedZeroCounts()
    {
        Fixed(LineDirection.Expense, 1000, [null, null, null], 3).ShouldBe(LineJudgement.NotKnown);
        Fixed(LineDirection.Expense, 1000, [0m, null, 1000], 3)
            .ShouldBe(new LineJudgement(VarianceBand.Better, "R1 000 under to date"));
    }

    [Test]
    public void ALineUnderAnUnsortedSplitIsNotJudged()
    {
        FixedAndEventJudge.Judge(LineType.Fixed, LineDirection.Expense, Plan(1000), Recorded([1900]), 1, isUnsorted: true)
            .ShouldBe(LineJudgement.NotKnown);
    }

    [Test]
    public void AnEventLineIsJudgedYearToDateSoALatePaymentNetsOut()
    {
        decimal[] planned = [0, 0, 0, 3000, 0, 0, 0, 0, 0, 0, 0, 0];
        decimal?[] paidLate = [null, null, null, 0m, 3000m, null, null, null, null, null, null, null];

        FixedAndEventJudge.Judge(LineType.Event, LineDirection.Expense, planned, paidLate, 5)
            .ShouldBe(new LineJudgement(VarianceBand.OnPlan, null));
    }

    [Test]
    public void AnEventLineSaysHowMuchOverOrUnderForTheYear()
    {
        decimal[] planned = [0, 0, 0, 3000, 0, 0, 0, 0, 0, 0, 0, 0];
        decimal?[] recorded = [null, null, null, 3200m, null, null, null, null, null, null, null, null];

        FixedAndEventJudge.Judge(LineType.Event, LineDirection.Expense, planned, recorded, 6)
            .ShouldBe(new LineJudgement(VarianceBand.Worse, "R200 over for the year"));
    }

    [Test]
    public void AnEventAmountInAMonthWithNothingPlannedIsVarianceAgainstZero()
    {
        decimal?[] recorded = [null, 800m, null, null, null, null, null, null, null, null, null, null];

        FixedAndEventJudge.Judge(LineType.Event, LineDirection.Expense, Plan(0), recorded, 3)
            .ShouldBe(new LineJudgement(VarianceBand.WellWorse, "R800 over for the year"));
    }

    [Test]
    public void AnEventLineNeverSaysThePriceMayHaveChanged()
    {
        decimal[] planned = [1000, 1000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        decimal?[] recorded = [1200m, 1200m, null, null, null, null, null, null, null, null, null, null];

        FixedAndEventJudge.Judge(LineType.Event, LineDirection.Expense, planned, recorded, 3).Text.ShouldBe("R400 over for the year");
    }

    [Test]
    public void OtherLineTypesAreNotJudgedHere() =>
        Should.Throw<ArgumentOutOfRangeException>(() =>
            FixedAndEventJudge.Judge(LineType.Variable, LineDirection.Expense, Plan(1000), Recorded([1000]), 1));

    private static LineJudgement Fixed(LineDirection direction, decimal plan, decimal?[] recorded, int completed) =>
        FixedAndEventJudge.Judge(LineType.Fixed, direction, Plan(plan), Recorded(recorded), completed);

    private static decimal[] Plan(decimal amount) => [.. Enumerable.Repeat(amount, 12)];

    private static decimal?[] Recorded(decimal?[] months) => [.. months, .. Enumerable.Repeat<decimal?>(null, 12 - months.Length)];
}
