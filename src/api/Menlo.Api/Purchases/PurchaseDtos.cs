using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;

namespace Menlo.Api.Purchases;

/// <summary>
/// What was bought with a payment, as it was when the payment was saved.
/// </summary>
/// <param name="Id">The purchase's ID.</param>
/// <param name="PaymentId">The payment it belongs to.</param>
/// <param name="Source">Where Menlo learned what was bought.</param>
/// <param name="Shop">The shop as printed, or <see langword="null"/> when it isn't known.</param>
/// <param name="Date">The date.</param>
/// <param name="IsRefund">Whether the items were returned.</param>
/// <param name="Total">The total paid, or paid back, in rands.</param>
/// <param name="Items">The items, in the order they were printed.</param>
/// <param name="Discounts">The discounts on everything that was bought, not on one item.</param>
/// <param name="FullPrice">What the items cost at full price together, in rands.</param>
/// <param name="DiscountOnItems">The discounts on single items together, in rands.</param>
/// <param name="DiscountOnWhole">The discounts on everything together, in rands.</param>
/// <param name="Difference">How much more the items come to than was paid, in rands, less when it is below zero, or 0 when they
/// add up.</param>
public sealed record PurchaseDto(
    Guid Id,
    Guid PaymentId,
    PurchaseSource Source,
    string? Shop,
    DateOnly Date,
    bool IsRefund,
    decimal Total,
    IReadOnlyList<PurchasedItemDto> Items,
    IReadOnlyList<PurchaseDiscountDto> Discounts,
    decimal FullPrice,
    decimal DiscountOnItems,
    decimal DiscountOnWhole,
    decimal Difference)
{
    internal static PurchaseDto From(Purchase purchase, IReadOnlyDictionary<int, SortedItem> sorted) => new(
        purchase.Id.Value,
        purchase.PaymentId.Value,
        purchase.Source,
        purchase.Shop,
        purchase.Date,
        purchase.IsRefund,
        purchase.Total.Amount,
        [
            .. purchase.Items
                .OrderBy(item => item.Position)
                .Select(item => new PurchasedItemDto(
                    item.Position,
                    item.Text,
                    item.Size,
                    item.Price?.Amount,
                    item.LineId?.Value,
                    item.Discount?.Amount,
                    item.Paid?.Amount,
                    sorted.GetValueOrDefault(item.Position)?.Origin))
        ],
        [.. purchase.Discounts.Select(discount => new PurchaseDiscountDto(discount.Text, discount.Amount.Amount))],
        purchase.FullPrice,
        purchase.DiscountOnItems,
        purchase.DiscountOnWhole,
        purchase.Difference);
}

/// <summary>
/// One item that was bought.
/// </summary>
/// <param name="Position">Its place among the items, from 1.</param>
/// <param name="Text">The text, or <see langword="null"/> when it wasn't read.</param>
/// <param name="Size">The size found in the text, or <see langword="null"/> when it has none.</param>
/// <param name="Price">The full price in rands, or <see langword="null"/> when it wasn't read. It is positive on a refund too.</param>
/// <param name="LineId">The budget line it landed on, or <see langword="null"/> for none.</param>
/// <param name="Discount">The discount on this item in rands, as a positive amount, or <see langword="null"/> when it has none.</param>
/// <param name="Paid">What was paid for it in rands, the price less the discount, or <see langword="null"/> when the price wasn't read.</param>
/// <param name="MatchOrigin">Where its match with a product comes from, or <see langword="null"/> while it is unsorted.</param>
public sealed record PurchasedItemDto(
    int Position,
    string? Text,
    string? Size,
    decimal? Price,
    Guid? LineId,
    decimal? Discount,
    decimal? Paid,
    MatchOrigin? MatchOrigin = null);

/// <summary>
/// A discount on everything that was bought.
/// </summary>
/// <param name="Text">What the receipt calls it, or <see langword="null"/> when that isn't known.</param>
/// <param name="Amount">How much was taken off in rands, as a positive amount.</param>
public sealed record PurchaseDiscountDto(string? Text, decimal Amount);
