using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases;

public sealed class UnsortedItemTests
{
    private static readonly Dictionary<SpellingKey, DateTimeOffset> NothingPutOff = [];

    [Test]
    public void TheNewestReceiptIsFirstInTheOrderItWasPrinted()
    {
        PurchaseId today = PurchaseId.NewId();
        UnmatchedItem[] items =
        [
            Item("Old", day: 1),
            Item("Second", day: 9, position: 2, purchase: today),
            Item("First", day: 9, position: 1, purchase: today),
            Item("Saved later", day: 9, savedAt: 11)
        ];

        TextsOf(UnsortedItem.ListOf(items, NothingPutOff)).ShouldBe(["Saved later", "First", "Second", "Old"]);
    }

    [Test]
    public void TheSameTextAtTheSameShopIsOneItemWithItsNewestReceipt()
    {
        UnmatchedItem old = Item("MILK 1L", day: 1);
        UnmatchedItem newest = Item("Milk 2L", day: 5);
        UnmatchedItem elsewhere = Item("Milk 2L", day: 3, shop: "Spar");

        IReadOnlyList<UnsortedItem> list = UnsortedItem.ListOf([old, elsewhere, newest], NothingPutOff);

        list.Select(item => item.Newest).ShouldBe([newest, elsewhere]);
        list[0].Items.ShouldBe([newest.Id, old.Id]);
    }

    [Test]
    public void WhatWasPutOffComesLastTheLongestAgoFirst()
    {
        UnmatchedItem bread = Item("Bread", day: 9);
        UnmatchedItem milk = Item("Milk", day: 8);
        UnmatchedItem eggs = Item("Eggs", day: 1);
        Dictionary<SpellingKey, DateTimeOffset> putOff = new() { [bread.Key] = At(12), [milk.Key] = At(10) };

        TextsOf(UnsortedItem.ListOf([bread, milk, eggs, Item("Bread", day: 20)], putOff)).ShouldBe(["Eggs", "Milk", "Bread"]);
    }

    private static string[] TextsOf(IReadOnlyList<UnsortedItem> items) => [.. items.Select(item => item.Newest.Text)];

    private static DateTimeOffset At(int hour) => new(2027, 1, 20, hour, 0, 0, TimeSpan.Zero);

    private static UnmatchedItem Item(string text, int day, int position = 1, PurchaseId? purchase = null, int savedAt = 9, string shop = "Pick n Pay") =>
        new(new PurchasedItemId(purchase ?? PurchaseId.NewId(), position), shop, MerchantKey.Of(shop), new DateOnly(2027, 1, day), At(savedAt), text, null, null);
}
