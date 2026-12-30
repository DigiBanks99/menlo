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

/// <summary>
/// Error indicating a product's name is blank or too long.
/// </summary>
public sealed class InvalidProductNameError()
    : PurchaseError("Product.InvalidName", $"Give it a name of up to {Entities.Product.MaxNameLength} characters.");

/// <summary>
/// Error indicating a group's name is blank or too long.
/// </summary>
public sealed class InvalidProductGroupNameError()
    : PurchaseError("ProductGroup.InvalidName", $"Give the group a name of up to {Entities.ProductGroup.MaxNameLength} characters.");

/// <summary>
/// Error indicating a product or a group isn't there any more.
/// </summary>
/// <param name="what">What was asked for.</param>
public sealed class ProductGoneError(string what)
    : PurchaseError("Product.Gone", $"That {what} isn't there any more. Choose another one.");

/// <summary>
/// Error indicating someone sorted an item already.
/// </summary>
/// <param name="answer">What it was sorted as.</param>
public sealed class AlreadySortedError(ItemAnswer answer)
    : PurchaseError("Purchase.AlreadySorted", $"Already sorted as {(answer is NotAProduct ? "not a product" : answer.Name)}.")
{
    /// <summary>Gets what it was sorted as.</summary>
    public ItemAnswer Answer { get; } = answer;
}

/// <summary>
/// Error indicating an item or its answer isn't what it was when a member opened it.
/// </summary>
public sealed class ItemChangedError()
    : PurchaseError("Purchase.ItemChanged", "This has changed since you opened it.");
