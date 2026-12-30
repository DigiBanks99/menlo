using Menlo.Lib.Receipts.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Receipts.ValueObjects;

public sealed class ReceiptDiscountTests
{
    [Test]
    public void ADiscountIsSharedInProportionAndTheCentLeftOverGoesToTheLargestSplit()
    {
        ReceiptDiscount.Share(15m, [200m, 62.95m]).ShouldBe([11.41m, 3.59m]);
        ReceiptDiscount.Share(15m, [62.95m, 200m]).ShouldBe([3.59m, 11.41m]);
    }

    [Test]
    public void TheCentLeftOverGoesToTheFirstOfEqualSplits() =>
        ReceiptDiscount.Share(10m, [50m, 50m, 50m]).ShouldBe([3.34m, 3.33m, 3.33m]);

    [Test]
    public void OneSplitTakesAllOfIt() => ReceiptDiscount.Share(15m, [40m]).ShouldBe([15m]);

    [Test]
    public void ADiscountAsLargeAsTheSplitsTakesAllOfThem() => ReceiptDiscount.Share(50m, [20m, 30m]).ShouldBe([20m, 30m]);

    [Test]
    public void ADiscountLargerThanTheSplitsIsNotShared() => ReceiptDiscount.Share(50.01m, [20m, 30m]).ShouldBe([0m, 0m]);

    [Test]
    public void NothingIsSharedWithoutADiscountOrSplits()
    {
        ReceiptDiscount.Share(0m, [20m, 30m]).ShouldBe([0m, 0m]);
        ReceiptDiscount.Share(15m, []).ShouldBeEmpty();
    }
}
