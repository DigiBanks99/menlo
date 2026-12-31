using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Errors;
using Menlo.Lib.Receipts.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Receipts.ValueObjects;

public sealed class CheckedItemsTests
{
    private static readonly LineId Groceries = LineId.NewId();
    private static readonly LineId Household = LineId.NewId();
    private static readonly CategoryId Home = CategoryId.NewId();

    private static readonly ReceiptLine Bread = new("Bread", Zar(34.99m));
    private static readonly ReceiptLine Coffee = new("Coffee", Zar(89.99m), Zar(20m));
    private static readonly ReceiptLine Soap = new("Soap", Zar(12m));

    // Bread and coffee are proposed on Groceries, and soap on Household
    private static ReceiptReading Reading { get; } = ReceiptReading.Empty with
    {
        Lines = [Bread, Coffee, Soap],
        Discounts = [new("Loyalty", Zar(5m))],
        Splits = ProposedSplit.Group([Bread, Coffee, Soap], [new(Groceries, null), new(Groceries, null), new(Household, null)])
    };

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static CheckedItems Checked(params CheckedItem[] items) => CheckedItems.Of(Reading, items, Reading.Discounts).Value;

    private static (LineId? Line, CategoryId? Category, decimal Amount)[] SplitsOf(CheckedItems items) =>
        [.. items.Splits.Select(split => (split.LineId, split.CategoryId, split.Amount.Amount))];

    [Test]
    public void WithoutCorrectionsTheSplitsAreAsTheyWereProposed()
    {
        CheckedItems items = CheckedItems.Of(Reading);

        SplitsOf(items).ShouldBe([.. Reading.Splits.Select(split => (split.LineId, split.CategoryId, split.Amount.Amount))]);
        items.Discounts.ShouldBe(Reading.Discounts);
        items.DifferenceFrom(Zar(111.98m)).ShouldBe(0m);
    }

    [Test]
    public void ACorrectedPriceChangesItsSplitAndTheDifference()
    {
        CheckedItems items = Checked(new(Bread with { Description = "Rye bread", Amount = Zar(54.99m) }, 1), new(Coffee, 2), new(Soap, 3));

        SplitsOf(items).ShouldBe([(Groceries, null, 124.98m), (Household, null, 12m)]);
        items.DifferenceFrom(Zar(111.98m)).ShouldBe(20m);
    }

    [Test]
    public void AnAddedItemIsUnsortedAndARemovedOneLeavesItsSplit()
    {
        CheckedItems items = Checked(new(Coffee, 2), new(Soap, 3), new(new("Milk", Zar(30m)), null));

        SplitsOf(items).ShouldBe([(Groceries, null, 69.99m), (Household, null, 12m), (null, null, 30m)]);
        items.DifferenceFrom(Zar(111.98m)).ShouldBe(-4.99m);
    }

    [Test]
    public void ASplitWithoutItemsGoes() => SplitsOf(Checked(new CheckedItem(Soap, 3))).ShouldBe([(Household, null, 12m)]);

    [Test]
    public void AnAddedItemJoinsTheItemsWithoutACategoryNotTheOnesWithOne()
    {
        ReceiptLine[] lines = [Bread, Soap];
        ReceiptReading reading = Reading with { Lines = lines, Splits = ProposedSplit.Group(lines, [new(null, Home), ItemPlacement.Unsorted]) };

        CheckedItems items = CheckedItems.Of(reading, [new(Bread, 1), new(Soap, 2), new(new("Milk", Zar(30m)), null)], []).Value;

        SplitsOf(items).ShouldBe([(null, Home, 34.99m), (null, null, 42m)]);
    }

    [Test]
    public void ARowWithNeitherATextNorAPriceIsLeftOut()
    {
        CheckedItems items = Checked(new(new(" ", null, Zar(3m)), 1), new(new("Milk", null), null));

        items.Items.Select(item => item.Line.Description).ShouldBe(["Milk"]);
        items.Splits.ShouldBeEmpty();
        items.DifferenceFrom(Zar(0m)).ShouldBe(-5m);
    }

    [Test]
    public void WhatBreaksALimitIsRefused()
    {
        CheckedItem[] tooMany = [.. Enumerable.Repeat(new CheckedItem(Soap, null), CheckedItems.MaxItems + 1)];
        CheckedItem[][] refused =
        [
            tooMany,
            [new(new(new string('a', CheckedItems.MaxTextLength + 1), null), null)],
            [new(new("Milk", Zar(-0.01m)), null)],
            [new(new("Milk", Zar(5m), Zar(-1m)), null)]
        ];

        refused.ShouldAllBe(items => CheckedItems.Of(Reading, items, Array.Empty<ReceiptDiscount>()).IsFailure);
        CheckedItems.Of(Reading, [], [new(null, Zar(-1m))]).Error.ShouldBeOfType<InvalidReceiptItemsError>();
        CheckedItems.Of(Reading, tooMany[1..], []).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void WhatWasReadAndNotChangedIsNeverRefused()
    {
        ReceiptLine odd = new(new string('a', CheckedItems.MaxTextLength + 1), Zar(-5m));
        ReceiptReading reading = Reading with { Lines = [odd] };

        CheckedItems.Of(reading, [new(odd, 1)], []).IsSuccess.ShouldBeTrue();
    }
}
