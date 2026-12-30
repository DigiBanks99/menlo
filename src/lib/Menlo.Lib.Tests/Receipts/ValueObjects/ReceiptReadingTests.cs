using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Receipts.ValueObjects;

public sealed class ReceiptReadingTests
{
    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    // Coffee at R90 less R20, bread at R30, and R15 off the whole receipt
    private static ReceiptReading Discounted(decimal? total) => ReceiptReading.Empty with
    {
        Total = total is { } paid ? Zar(paid) : null,
        Lines = [new("Coffee", Zar(90m), Zar(20m)), new("Bread", Zar(30m))],
        Discounts = [new("Loyalty", Zar(15m))]
    };

    [Test]
    [Arguments(85, 0)]
    [Arguments(80, 5)]
    [Arguments(100, -15)]
    public void TheDifferenceIsHowMuchMoreTheItemsComeToThanWasPaid(decimal total, decimal difference) =>
        Discounted(total).Difference.ShouldBe(difference);

    [Test]
    public void ThereIsNoDifferenceWithoutATotal() => Discounted(null).Difference.ShouldBeNull();

    [Test]
    public void AnItemWithoutAPriceCountsAsNothing() =>
        (Discounted(85m) with { Lines = [new("Coffee", null), new("Bread", Zar(100m))] }).Difference.ShouldBe(0m);

    [Test]
    public void DiscountsThatWereAlreadyInThePricesAreDropped()
    {
        ReceiptReading reading = Discounted(120m).WithoutDiscountsAlreadyInThePrices();

        reading.Lines.ShouldBe([new("Coffee", Zar(90m)), new("Bread", Zar(30m))]);
        reading.Discounts.ShouldBeEmpty();
        reading.Difference.ShouldBe(0m);
    }

    [Test]
    [Arguments(85)]
    [Arguments(100)]
    [Arguments(null)]
    public void OtherDiscountsAreKept(int? total)
    {
        ReceiptReading reading = Discounted(total);

        reading.WithoutDiscountsAlreadyInThePrices().ShouldBeSameAs(reading);
    }
}
