using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;

namespace Menlo.Lib.Purchases;

/// <summary>
/// What was bought, as every other feature records it and asks for it.
/// </summary>
public interface IPurchases
{
    /// <summary>
    /// Records what was bought with a payment. It is saved together with the payment, when the caller saves.
    /// </summary>
    /// <param name="purchase">What was bought.</param>
    /// <returns>The new purchase's ID, or why it is refused: it has no items, or an item has neither a text nor a price.</returns>
    Result<PurchaseId, PurchaseError> Record(NewPurchase purchase);

    /// <summary>
    /// Reads what was bought with a payment.
    /// </summary>
    /// <param name="paymentId">The payment.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The purchase with its items, or <see langword="null"/> when they aren't known.</returns>
    Task<Purchase?> OfPaymentAsync(PaymentId paymentId, CancellationToken cancellationToken);

    /// <summary>
    /// Counts the items bought with each of some payments, and tells whether they add up.
    /// </summary>
    /// <param name="paymentIds">The payments.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The count for each payment whose items are known. A payment that is left out has none.</returns>
    Task<IReadOnlyDictionary<PaymentId, ItemCount>> CountItemsAsync(IReadOnlyCollection<PaymentId> paymentIds, CancellationToken cancellationToken);

    /// <summary>
    /// Reads what the items of a purchase are.
    /// </summary>
    /// <param name="purchaseId">The purchase.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The product of each sorted item, or that it isn't one, and where that comes from, by the item's position. An item that is left out is unsorted.</returns>
    Task<IReadOnlyDictionary<int, SortedItem>> AnswersOfAsync(PurchaseId purchaseId, CancellationToken cancellationToken);
}

/// <summary>
/// How many items a purchase has, and whether they add up to what was paid.
/// </summary>
/// <param name="PurchaseId">The purchase.</param>
/// <param name="Items">How many items it has, at least one.</param>
/// <param name="Difference">How much more they come to than was paid, less when it is below zero, or 0 when they add up.</param>
public sealed record ItemCount(PurchaseId PurchaseId, int Items, decimal Difference);
