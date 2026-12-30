using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Receipts.ValueObjects;

public sealed class ProposedSplitTests
{
    private static readonly LineId Groceries = LineId.NewId();
    private static readonly LineId Toiletries = LineId.NewId();
    private static readonly CategoryId School = CategoryId.NewId();

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static ReceiptLine Item(string? description, decimal? amount) => new(description, amount is { } value ? Zar(value) : null);

    [Test]
    public void ItemsOnTheSameLineAreOneSplit()
    {
        ReceiptLine[] items = [Item("Bread", 19.90m), Item("Soap", 12m), Item("Milk", 30.10m)];
        ItemPlacement[] placements = [new(Groceries, null), new(Toiletries, null), new(Groceries, null)];

        IReadOnlyList<ProposedSplit> splits = ProposedSplit.Group(items, placements);

        ItShouldMakeOneSplitPerLineInTheOrderTheSlipNamesThem();
        ItShouldAddUpEachSplitsItems();
        ItShouldKeepTheItemsInTheirSplits();

        void ItShouldMakeOneSplitPerLineInTheOrderTheSlipNamesThem() =>
            splits.Select(s => s.LineId).ShouldBe([Groceries, Toiletries]);

        void ItShouldAddUpEachSplitsItems() => splits.Select(s => s.Amount).ShouldBe([Zar(50m), Zar(12m)]);

        void ItShouldKeepTheItemsInTheirSplits() => splits[0].Items.ShouldBe([items[0], items[2]]);
    }

    [Test]
    public void ItemsNotPlacedAreUnsortedAfterTheSplitsOnLines()
    {
        ReceiptLine[] items = [Item("Mystery", 10m), Item("Pens", 25m), Item("Bread", 20m), Item("Ruler", 5m), Item("Thing", 1m)];
        ItemPlacement[] placements =
        [
            ItemPlacement.Unsorted,
            new(null, School),
            new(Groceries, null),
            new(null, School),
            ItemPlacement.Unsorted
        ];

        IReadOnlyList<ProposedSplit> splits = ProposedSplit.Group(items, placements);

        ItShouldPutTheLineFirst();
        ItShouldGroupUnsortedItemsByCategory();
        ItShouldMarkThemUnsorted();

        void ItShouldPutTheLineFirst() => splits[0].LineId.ShouldBe(Groceries);

        void ItShouldGroupUnsortedItemsByCategory() => splits.Skip(1)
            .Select(s => (s.CategoryId, s.Amount))
            .ShouldBe([(School, Zar(30m)), (null, Zar(11m))], ignoreOrder: true);

        void ItShouldMarkThemUnsorted() => splits.Select(s => s.IsUnsorted).ShouldBe([false, true, true]);
    }

    [Test]
    public void ItemsTheModelDidNotAnswerForAreUnsorted()
    {
        ReceiptLine[] items = [Item("Bread", 20m), Item("Milk", 30m)];

        IReadOnlyList<ProposedSplit> splits = ProposedSplit.Group(items, [new ItemPlacement(Groceries, null)]);

        ItShouldLeaveTheRestUnsorted();

        void ItShouldLeaveTheRestUnsorted() =>
            splits.Select(s => (s.LineId, s.Amount)).ShouldBe([(Groceries, Zar(20m)), (null, Zar(30m))]);
    }

    [Test]
    public void ItemsWithoutAnAmountAddNothing()
    {
        ReceiptLine[] items = [Item("Bread", 20m), Item("Smudged", null), Item(null, null)];

        IReadOnlyList<ProposedSplit> splits = ProposedSplit.Group(
            items, [new ItemPlacement(Groceries, null), new ItemPlacement(Groceries, null), ItemPlacement.Unsorted]);

        ItShouldCountOnlyItemsWithAnAmount();

        void ItShouldCountOnlyItemsWithAnAmount() => splits.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            s => s.Amount.ShouldBe(Zar(20m)),
            s => s.Items.Count.ShouldBe(1));
    }

    [Test]
    public void NoItemsMakeNoSplits() => ProposedSplit.Group([], []).ShouldBeEmpty();

    [Test]
    public void AnItemCountsAtWhatWasPaidForIt()
    {
        ReceiptLine[] items = [Item("Coffee", 90m) with { Discount = Zar(20m) }, Item("Bread", 30m)];

        ProposedSplit.Group(items, [new(Groceries, null), new(Groceries, null)]).ShouldHaveSingleItem().Amount.ShouldBe(Zar(100m));
    }
}
