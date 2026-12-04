using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// What a year's payment splits add up to for each line and month, and for each category's unsorted splits.
/// </summary>
public sealed class ActualsTests
{
    private static readonly LineId Water = LineId.NewId();
    private static readonly LineId Rates = LineId.NewId();
    private static readonly CategoryId Home = CategoryId.NewId();

    [Test]
    public void ALineAddsUpItsSplitsInAMonth()
    {
        Actuals actuals = Actuals.From(
        [
            OnLine(PaymentKind.ExpensePayment, 3, Water, 600.25m),
            OnLine(PaymentKind.ExpensePayment, 3, Water, 400m),
            OnLine(PaymentKind.ExpensePayment, 4, Water, 50m)
        ]);

        actuals.ForLine(Water, 3).ShouldBe(1000.25m);
        actuals.ForLine(Water, 4).ShouldBe(50m);
    }

    [Test]
    public void ARefundLowersTheActualItIsOn()
    {
        Actuals actuals = Actuals.From(
        [
            OnLine(PaymentKind.ExpensePayment, 3, Water, 600m),
            OnLine(PaymentKind.Refund, 3, Water, 150m)
        ]);

        actuals.ForLine(Water, 3).ShouldBe(450m);
    }

    [Test]
    public void AnIncomePaymentAddsToTheIncomeLineItIsOn()
    {
        Actuals actuals = Actuals.From([OnLine(PaymentKind.IncomePayment, 1, Water, 32000m)]);

        actuals.ForLine(Water, 1).ShouldBe(32000m);
    }

    [Test]
    public void ALineWithNothingRecordedHasNoActualButACapturedZeroDoes()
    {
        Actuals actuals = Actuals.From([OnLine(PaymentKind.ExpensePayment, 3, Water, 0m)]);

        actuals.ForLine(Water, 3).ShouldBe(0m);
        actuals.ForLine(Water, 4).ShouldBeNull();
        actuals.ForLine(Rates, 3).ShouldBeNull();
        Actuals.None.ForLine(Water, 3).ShouldBeNull();
    }

    [Test]
    public void UnsortedSplitsAddUpPerCategoryAndMonthApartFromTheLines()
    {
        Actuals actuals = Actuals.From(
        [
            Unsorted(PaymentKind.ExpensePayment, 3, Home, 200m),
            Unsorted(PaymentKind.ExpensePayment, 3, Home, 100m),
            Unsorted(PaymentKind.Refund, 3, Home, 20m),
            OnLine(PaymentKind.ExpensePayment, 3, Water, 600m)
        ]);

        actuals.UnsortedFor(Home, 3).ShouldBe(280m);
        actuals.UnsortedFor(Home, 4).ShouldBeNull();
        actuals.ForLine(Water, 3).ShouldBe(600m);
    }

    [Test]
    public void ALineWithNothingRecordedTakesItsPlanAsAStandIn()
    {
        Actuals actuals = Actuals.From([OnLine(PaymentKind.ExpensePayment, 3, Water, 600m)]);

        actuals.ActualFor(Rates, Home, 3, 800m).ShouldBe(new LineActual(800m, IsStandIn: true));
        actuals.ActualFor(Water, Home, 4, 450m).ShouldBe(new LineActual(450m, IsStandIn: true));
    }

    [Test]
    public void ARecordedMonthKeepsItsSplitsAndDoesNotStandIn()
    {
        Actuals actuals = Actuals.From([OnLine(PaymentKind.ExpensePayment, 3, Water, 600m)]);

        actuals.ActualFor(Water, Home, 3, 800m).ShouldBe(new LineActual(600m, IsStandIn: false));
    }

    [Test]
    public void ACapturedZeroCountsAsRecordedSoItDoesNotStandIn()
    {
        Actuals actuals = Actuals.From([OnLine(PaymentKind.ExpensePayment, 3, Water, 0m)]);

        actuals.ActualFor(Water, Home, 3, 800m).ShouldBe(new LineActual(0m, IsStandIn: false));
    }

    [Test]
    public void AnUnsortedSplitTurnsOffTheStandInOfUnrecordedLinesInItsCategoryThatMonthOnly()
    {
        Actuals actuals = Actuals.From(
        [
            Unsorted(PaymentKind.ExpensePayment, 3, Home, 100m),
            OnLine(PaymentKind.ExpensePayment, 3, Water, 600m)
        ]);

        actuals.ActualFor(Rates, Home, 3, 800m).ShouldBeNull();
        actuals.ActualFor(Rates, Home, 4, 800m).ShouldBe(new LineActual(800m, IsStandIn: true));
        actuals.ActualFor(Water, Home, 3, 800m).ShouldBe(new LineActual(600m, IsStandIn: false));
        actuals.ActualFor(Rates, CategoryId.NewId(), 3, 800m).ShouldBe(new LineActual(800m, IsStandIn: true));
    }

    [Test]
    public void AnUnsortedZeroAlsoTurnsOffTheStandIn()
    {
        Actuals actuals = Actuals.From([Unsorted(PaymentKind.ExpensePayment, 3, Home, 0m)]);

        actuals.ActualFor(Rates, Home, 3, 800m).ShouldBeNull();
    }

    private static ActualSplit OnLine(PaymentKind kind, int month, LineId line, decimal amount) =>
        new(kind, month, line, null, amount);

    private static ActualSplit Unsorted(PaymentKind kind, int month, CategoryId category, decimal amount) =>
        new(kind, month, null, category, amount);
}
