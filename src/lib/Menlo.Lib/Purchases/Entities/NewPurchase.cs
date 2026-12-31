using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// What a purchase is recorded from.
/// </summary>
/// <param name="PaymentId">The payment it belongs to.</param>
/// <param name="Source">Where Menlo learned what was bought.</param>
/// <param name="Shop">The shop as printed, or <see langword="null"/> when it isn't known.</param>
/// <param name="Date">The date.</param>
/// <param name="IsRefund">Whether the items were returned.</param>
/// <param name="Total">The total paid, or paid back.</param>
/// <param name="Items">The items, in the order they were printed.</param>
public sealed record NewPurchase(
    PaymentId PaymentId,
    PurchaseSource Source,
    string? Shop,
    DateOnly Date,
    bool IsRefund,
    Money Total,
    IReadOnlyList<NewPurchasedItem> Items)
{
    /// <summary>Gets the discounts on everything, not on one item.</summary>
    public IReadOnlyList<PurchaseDiscount> Discounts { get; init; } = [];
}

/// <summary>
/// One item of a new purchase. It has a text or a price, or both.
/// </summary>
/// <param name="Text">The text, or <see langword="null"/> when it wasn't read.</param>
/// <param name="Price">The full price, or <see langword="null"/> when it wasn't read.</param>
/// <param name="LineId">The budget line it landed on, or <see langword="null"/> for none.</param>
/// <param name="Discount">The discount on this item, as a positive amount, or <see langword="null"/> when it has none.</param>
/// <param name="Answer">What a member said it is already, or <see langword="null"/> when they said nothing.</param>
public sealed record NewPurchasedItem(string? Text, Money? Price, LineId? LineId, Money? Discount = null, GivenAnswer? Answer = null);
