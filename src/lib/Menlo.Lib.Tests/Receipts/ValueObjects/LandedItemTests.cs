using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Receipts.ValueObjects;

public sealed class LandedItemTests
{
    private static readonly LineId Groceries = LineId.NewId();
    private static readonly LineId Toiletries = LineId.NewId();
    private static readonly LineId Gifts = LineId.NewId();
    private static readonly CategoryId Home = CategoryId.NewId();

    private static readonly ReceiptLine Bread = new("Bread", Zar(20m));
    private static readonly ReceiptLine Soap = new("Soap", Zar(12m));
    private static readonly ReceiptLine NoPrice = new("Milk", null);

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    // Bread is proposed on Groceries and soap on Toiletries. Milk has no price, so it is in no proposed split.
    private static ReceiptReading Reading { get; } = Read([Bread, Soap, NoPrice], [new(Groceries, null), new(Toiletries, null), new(Groceries, null)]);

    private static ReceiptReading Read(ReceiptLine[] lines, ItemPlacement[] placements) =>
        ReceiptReading.Empty with { Lines = lines, Splits = ProposedSplit.Group(lines, placements) };

    private static LineId?[] LinesOf(ReceiptReading reading, params LineId?[] saved) => [.. LandedItem.Of(CheckedItems.Of(reading), saved).Select(landed => landed.LineId)];

    [Test]
    public void AnItemIsOnTheLineOfItsProposedSplitWhileThePaymentHasThatLine() =>
        LinesOf(Reading, Groceries, Toiletries).ShouldBe([Groceries, Toiletries, null]);

    [Test]
    public void AnItemWhoseSplitWasMovedIsOnNoLineWhenThePaymentHasSeveral()
    {
        LinesOf(Reading, Groceries, Gifts).ShouldBe([Groceries, null, null]);
        LinesOf(Reading, Groceries, null).ShouldBe([Groceries, null, null]);
    }

    [Test]
    public void EveryItemIsOnThePaymentsOnlyLine()
    {
        LinesOf(Reading, Gifts).ShouldBe([Gifts, Gifts, Gifts]);
        LinesOf(Reading, Gifts, Gifts).ShouldBe([Gifts, Gifts, Gifts]);
    }

    [Test]
    public void NoItemIsOnALineWhenThePaymentIsUnsorted()
    {
        ReceiptReading unsorted = Read([Bread], [new(null, Home)]);

        LinesOf(Reading, (LineId?)null).ShouldBe([null, null, null]);
        LinesOf(unsorted, Groceries, Gifts).ShouldBe([null]);
    }

    [Test]
    public void TwoOfTheSameItemCanBeOnDifferentLines()
    {
        ReceiptReading twice = Read([Bread, Bread with { }], [new(Groceries, null), new(Gifts, null)]);

        LinesOf(twice, Groceries, Gifts).ShouldBe([Groceries, Gifts]);
    }

    [Test]
    public void AnItemWithNeitherATextNorAnAmountIsLeftOut()
    {
        ReceiptReading reading = Read([Bread, new(" ", null), NoPrice], []);

        LandedItem.Of(CheckedItems.Of(reading), [Groceries]).Select(landed => landed.Item).ShouldBe([Bread, NoPrice]);
    }

    [Test]
    public void AnAddedItemIsOnlyOnThePaymentsOnlyLine()
    {
        CheckedItems items = CheckedItems.Of(Reading, [new(Bread with { Description = "Rye" }, 1), new(Bread, null)], []).Value;

        LandedItem.Of(items, [Groceries, Gifts]).Select(landed => landed.LineId).ShouldBe([Groceries, null]);
        LandedItem.Of(items, [Gifts]).Select(landed => landed.LineId).ShouldBe([Gifts, Gifts]);
    }
}
