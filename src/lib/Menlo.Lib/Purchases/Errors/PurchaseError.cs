using Menlo.Lib.Common.Abstractions;

namespace Menlo.Lib.Purchases.Errors;

/// <summary>
/// Base class for purchase domain errors.
/// </summary>
/// <param name="code">Machine-readable error code.</param>
/// <param name="message">Human-readable error message.</param>
public class PurchaseError(string code, string message) : Error(code, message);

/// <summary>
/// Error indicating a purchase was recorded without items.
/// </summary>
public sealed class PurchaseWithoutItemsError()
    : PurchaseError("Purchase.WithoutItems", "A purchase has at least one item.");

/// <summary>
/// Error indicating an item of a purchase has neither a text nor a price.
/// </summary>
/// <param name="position">Which item it was, from 1.</param>
public sealed class EmptyPurchasedItemError(int position)
    : PurchaseError("Purchase.EmptyItem", $"Item {position} has neither a text nor a price.")
{
    /// <summary>Gets which item it was, from 1.</summary>
    public int Position { get; } = position;
}

/// <summary>
/// Error indicating Menlo doesn't know what was bought with a payment.
/// </summary>
/// <param name="paymentId">The payment.</param>
public sealed class ItemsNotKnownError(Guid paymentId)
    : PurchaseError("Purchase.ItemsNotKnown", $"The items of payment {paymentId} aren't known.")
{
    /// <summary>Gets the payment.</summary>
    public Guid PaymentId { get; } = paymentId;
}
