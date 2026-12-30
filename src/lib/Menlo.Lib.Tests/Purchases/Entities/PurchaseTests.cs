using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.Errors;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.Entities;

public sealed class PurchaseTests
{
    private static readonly LineId Groceries = LineId.NewId();

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static NewPurchase Bought(string? shop, params NewPurchasedItem[] items) =>
        new(PaymentId.NewId(), PurchaseSource.Receipt, shop, new DateOnly(2026, 3, 14), false, Zar(50m), items);

    [Test]
    public void APurchaseKeepsWhatWasPrinted()
    {
        NewPurchase bought = Bought(
            " Pick n Pay #12 ",
            new NewPurchasedItem(" PNP TOM PRSV 450G ", Zar(34.99m), Groceries),
            new NewPurchasedItem("ROLLS", null, null),
            new NewPurchasedItem(" ", Zar(15.01m), null));

        Purchase purchase = Purchase.Record(bought).Value;

        ItShouldKeepThePurchase();
        ItShouldNumberTheItemsInTheirOrder();

        void ItShouldKeepThePurchase() => purchase.ShouldSatisfyAllConditions(
            p => p.PaymentId.ShouldBe(bought.PaymentId),
            p => p.Source.ShouldBe(PurchaseSource.Receipt),
            p => p.Shop.ShouldBe("Pick n Pay #12"),
            p => p.ShopKey!.Value.ShouldBe("pick n pay"),
            p => p.Date.ShouldBe(bought.Date),
            p => p.IsRefund.ShouldBeFalse(),
            p => p.Total.ShouldBe(Zar(50m)));

        void ItShouldNumberTheItemsInTheirOrder() => purchase.Items
            .Select(item => (item.Position, item.Text, item.Size, item.Price, item.LineId))
            .ShouldBe(
            [
                (1, "PNP TOM PRSV 450G", "450G", Zar(34.99m), Groceries),
                (2, "ROLLS", null, null, null),
                (3, null, null, Zar(15.01m), null)
            ]);
    }

    [Test]
    [Arguments(null)]
    [Arguments(" ")]
    public void AShopThatIsNotKnownHasNoKey(string? shop)
    {
        Purchase purchase = Purchase.Record(Bought(shop, new NewPurchasedItem("ROLLS", null, null))).Value;

        purchase.Shop.ShouldBeNull();
        purchase.ShopKey.ShouldBeNull();
    }

    [Test]
    public void APurchaseWithoutItemsIsRefused()
    {
        Result<Purchase, PurchaseError> purchase = Purchase.Record(Bought("Pick n Pay"));

        purchase.IsFailure.ShouldBeTrue();
        purchase.Error.ShouldBeOfType<PurchaseWithoutItemsError>();
    }

    [Test]
    public void AnItemWithNeitherATextNorAPriceIsRefused()
    {
        Result<Purchase, PurchaseError> purchase = Purchase.Record(
            Bought("Pick n Pay", new NewPurchasedItem("ROLLS", null, null), new NewPurchasedItem(" ", null, Groceries)));

        purchase.IsFailure.ShouldBeTrue();
        purchase.Error.ShouldBeOfType<EmptyPurchasedItemError>().Position.ShouldBe(2);
    }

    [Test]
    [Arguments(65, 0)]
    [Arguments(45, 20)]
    [Arguments(70, -5)]
    public void TheDifferenceIsHowMuchMoreTheItemsComeToThanWasPaid(decimal total, decimal difference)
    {
        Purchase purchase = Purchase.Record(Discounted(total, 70m)).Value;

        purchase.ShouldSatisfyAllConditions(
            p => p.FullPrice.ShouldBe(100m),
            p => p.DiscountOnItems.ShouldBe(20m),
            p => p.DiscountOnWhole.ShouldBe(15m),
            p => p.Difference.ShouldBe(difference),
            p => p.Discounts.ShouldBe([new("Loyalty", Zar(10m)), new(null, Zar(5m))]),
            p => p.Items.Select(item => (item.Discount, item.Paid)).ShouldBe([(Zar(20m), Zar(50m)), (null, Zar(30m))]));
    }

    [Test]
    public void AnItemWithoutAPriceCountsAsNothingSoThePurchaseDoesntAddUp()
    {
        Purchase purchase = Purchase.Record(Discounted(65m, null)).Value;

        purchase.Items[0].Paid.ShouldBeNull();
        purchase.Difference.ShouldBe(-70m);
    }

    // Coffee less R20, bread at R30, and R15 off everything
    private static NewPurchase Discounted(decimal total, decimal? coffee) =>
        Bought(
            "Pick n Pay",
            new NewPurchasedItem("COFFEE", coffee is { } price ? Zar(price) : null, Groceries, Zar(20m)),
            new NewPurchasedItem("BREAD", Zar(30m), Groceries)) with
        {
            Total = Zar(total),
            Discounts = [new("Loyalty", Zar(10m)), new(null, Zar(5m))]
        };
}
