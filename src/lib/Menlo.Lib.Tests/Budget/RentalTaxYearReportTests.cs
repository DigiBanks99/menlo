using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// A rental unit's rental profit for the tax year March 2027 to February 2028, with the current month pinned to
/// August 2027.
/// </summary>
public sealed class RentalTaxYearReportTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly DateOnly January2027 = new(2027, 1, 1);
    private static readonly DateOnly August2027 = new(2027, 8, 1);
    private static readonly HashSet<UserId> Members = [Wilma];
    private static readonly IReadOnlySet<RentalUnitId> Units = new HashSet<RentalUnitId> { Flat };

    [Test]
    public void WithNoBudgetForNextYearPastMonthsAreActualTheRestOfThisYearPlannedAndTheNewYearProjected()
    {
        (BudgetAggregate budget, Line water, Line recovery) = NewBudget(2027, 3_000m, 1_500m);
        Actuals actuals = Actuals.From(
        [
            new ActualSplit(PaymentKind.IncomePayment, 4, recovery.Id, null, 1_000m),
            new ActualSplit(PaymentKind.ExpensePayment, 6, water.Id, null, 4_000m),
            new ActualSplit(PaymentKind.IncomePayment, 6, recovery.Id, null, 1_200m)
        ]);

        RentalTaxYearReport report = RentalTaxYearReport.Of(2027, Flat, Of(budget, actuals), null, August2027);

        ItShouldRunMarchToFebruary();
        ItShouldLabelPastMonthsActual();
        ItShouldLabelTheRestOfThisYearPlanned();
        ItShouldLabelTheNewYearProjected();
        ItShouldUseRecordedAmountsForPastMonths();
        ItShouldStandThePlanInWherePastMonthsHaveNothingRecorded();
        ItShouldUseThePlanForMonthsToCome();
        ItShouldProjectJanuaryAndFebruaryFromDecember();
        ItShouldAddUpTheTotal();

        void ItShouldRunMarchToFebruary() => report.Months.Select(m => (m.Year, m.Month)).ShouldBe(
            [(2027, 3), (2027, 4), (2027, 5), (2027, 6), (2027, 7), (2027, 8), (2027, 9), (2027, 10), (2027, 11), (2027, 12), (2028, 1), (2028, 2)]);

        void ItShouldLabelPastMonthsActual() => report.Months.Take(5).ShouldAllBe(m => m.Label == TaxYearMonthLabel.Actual);

        void ItShouldLabelTheRestOfThisYearPlanned() => report.Months.Skip(5).Take(5).ShouldAllBe(m => m.Label == TaxYearMonthLabel.Planned);

        void ItShouldLabelTheNewYearProjected() => report.Months.Skip(10).ShouldAllBe(m => m.Label == TaxYearMonthLabel.Projected);

        void ItShouldUseRecordedAmountsForPastMonths() => report.Months[3].Profit.ShouldBe(0m);

        void ItShouldStandThePlanInWherePastMonthsHaveNothingRecorded() => report.Months[0].Profit.ShouldBe(1_500m);

        void ItShouldUseThePlanForMonthsToCome() => report.Months[5].Profit.ShouldBe(600m);

        void ItShouldProjectJanuaryAndFebruaryFromDecember() => report.Months.Skip(10).Select(m => m.Profit).ShouldBe([600m, 600m]);

        void ItShouldAddUpTheTotal() => report.Total.ShouldBe(report.Months.Sum(m => m.Profit));
    }

    [Test]
    public void AYearlyChangeDueInJanuaryOrFebruaryIsAppliedToTheProjection()
    {
        (BudgetAggregate budget, Line water, _) = NewBudget(2027, 3_000m, 1_500m);
        budget.AddYearlyChange(water.Id, 2, 10m, null, January2027).IsSuccess.ShouldBeTrue();

        RentalTaxYearReport report = RentalTaxYearReport.Of(2027, Flat, Of(budget), null, August2027);

        // December already plans R3,300 on water, so January is R3,300 less 30%, and February raises it again
        report.Months[10].Profit.ShouldBe(1_500m - (3_300m * 0.3m));
        report.Months[11].Profit.ShouldBe(1_500m - (3_630m * 0.3m));
    }

    [Test]
    public void AYearlyChangeDueLaterInTheYearIsNotAppliedToJanuaryOrFebruary()
    {
        (BudgetAggregate budget, Line water, _) = NewBudget(2027, 3_000m, 1_500m);
        budget.AddYearlyChange(water.Id, 5, 10m, null, January2027).IsSuccess.ShouldBeTrue();

        RentalTaxYearReport report = RentalTaxYearReport.Of(2027, Flat, Of(budget), null, August2027);

        report.Months.Skip(10).Select(m => m.Profit).ShouldBe([1_500m - (3_300m * 0.3m), 1_500m - (3_300m * 0.3m)]);
    }

    [Test]
    public void AnAmountYearlyChangeDueInJanuaryRaisesTheProjectedAmount()
    {
        (BudgetAggregate budget, Line water, _) = NewBudget(2027, 3_000m, 1_500m);
        budget.AddYearlyChange(water.Id, 1, null, Money.Create(100m, "ZAR").Value, January2027).IsSuccess.ShouldBeTrue();

        RentalTaxYearReport report = RentalTaxYearReport.Of(2027, Flat, Of(budget), null, August2027);

        report.Months[10].Profit.ShouldBe(1_500m - (3_200m * 0.3m));
    }

    [Test]
    public void WithABudgetForNextYearJanuaryAndFebruaryComeFromItAndAreNotProjected()
    {
        (BudgetAggregate thisYear, _, _) = NewBudget(2027, 3_000m, 1_500m);
        (BudgetAggregate nextYear, _, _) = NewBudget(2028, 1_000m, 2_000m);

        RentalTaxYearReport report = RentalTaxYearReport.Of(2027, Flat, Of(thisYear), Of(nextYear), August2027);

        report.Months.Skip(10).ShouldSatisfyAllConditions(
            months => months.ShouldAllBe(m => m.Label == TaxYearMonthLabel.Planned),
            months => months.Select(m => m.Profit).ShouldBe([2_000m, 2_000m]),
            months => months.Select(m => m.Year).ShouldBe([2028, 2028]));
    }

    [Test]
    public void ARentalUnitWithNoLinesHasNothingToReport()
    {
        (BudgetAggregate budget, _, _) = NewBudget(2027, 3_000m, 1_500m);

        RentalTaxYearReport report = RentalTaxYearReport.Of(2027, RentalUnitId.NewId(), Of(budget), null, August2027);

        report.ShouldSatisfyAllConditions(
            r => r.Months.ShouldAllBe(m => m.Profit == 0m),
            r => r.Total.ShouldBe(0m));
    }

    private static TaxYearBudget Of(BudgetAggregate budget, Actuals? actuals = null) =>
        new(budget.Year, budget.Lines, actuals ?? Actuals.None);

    // A R3,000 water line shared 30% with the flat from June, and R1,500 a month of utility recovery: R600 a month
    private static (BudgetAggregate Budget, Line Water, Line Recovery) NewBudget(int year, decimal water, decimal recovery)
    {
        DateOnly start = new(year, 1, 1);
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line waterLine = budget.AddLine(
            new NewLine(home.Id, "Water", LineDirection.Expense, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household),
            Members,
            new HashSet<BeneficiaryTagId>(),
            Units).Value;
        Line recoveryLine = budget.AddLine(
            new NewLine(home.Id, "Utility recovery", LineDirection.Income, LineType.Fixed, [new Payer(Wilma, 100)], Beneficiary.Household, RentalUnitId: Flat),
            Members,
            new HashSet<BeneficiaryTagId>(),
            Units).Value;
        budget.Commit(1, [Amount(waterLine, water), Amount(recoveryLine, recovery)], start);
        budget.SetRentalShare(waterLine.Id, Flat, 6, 30m, start, Units);

        return (budget, waterLine, recoveryLine);
    }

    private static LineAmount Amount(Line line, decimal amount) => new(line.Id, Money.Create(amount, "ZAR").Value);
}
