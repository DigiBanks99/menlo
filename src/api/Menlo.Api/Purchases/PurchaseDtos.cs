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
public sealed record PurchaseDto(
    Guid Id,
    Guid PaymentId,
    PurchaseSource Source,
    string? Shop,
    DateOnly Date,
    bool IsRefund,
    decimal Total,
    IReadOnlyList<PurchasedItemDto> Items)
{
    internal static PurchaseDto From(Purchase purchase) => new(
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
                .Select(item => new PurchasedItemDto(item.Position, item.Text, item.Size, item.Price?.Amount, item.LineId?.Value))
        ]);
}

/// <summary>
/// One item that was bought.
/// </summary>
/// <param name="Position">Its place among the items, from 1.</param>
/// <param name="Text">The text, or <see langword="null"/> when it wasn't read.</param>
/// <param name="Size">The size found in the text, or <see langword="null"/> when it has none.</param>
/// <param name="Price">The price in rands, or <see langword="null"/> when it wasn't read. It is positive on a refund too.</param>
/// <param name="LineId">The budget line it landed on, or <see langword="null"/> for none.</param>
public sealed record PurchasedItemDto(int Position, string? Text, string? Size, decimal? Price, Guid? LineId);
