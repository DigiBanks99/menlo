using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// Aggregate root for what was bought with one payment: the shop, the date, the total and the items. It keeps what was
/// printed, so nothing in it changes when the payment does. It is deleted with its payment.
/// </summary>
public sealed class Purchase : IAggregateRoot<PurchaseId>, IAuditable
{
    private readonly List<PurchasedItem> _items = [];

    private AuditInfo _audit;

    private Purchase(
        PurchaseId id,
        PaymentId paymentId,
        PurchaseSource source,
        string? shop,
        MerchantKey? shopKey,
        DateOnly date,
        bool isRefund,
        Money total)
    {
        Id = id;
        PaymentId = paymentId;
        Source = source;
        Shop = shop;
        ShopKey = shopKey;
        Date = date;
        IsRefund = isRefund;
        Total = total;
    }

    /// <summary>Gets the unique identifier for this purchase.</summary>
    public PurchaseId Id { get; }

    /// <summary>Gets the payment it belongs to.</summary>
    public PaymentId PaymentId { get; }

    /// <summary>Gets where Menlo learned what was bought.</summary>
    public PurchaseSource Source { get; }

    /// <summary>Gets the shop as printed, or <see langword="null"/> when it isn't known.</summary>
    public string? Shop { get; }

    /// <summary>Gets what tells the shop from another, or <see langword="null"/> when the shop isn't known.</summary>
    public MerchantKey? ShopKey { get; }

    /// <summary>Gets the date.</summary>
    public DateOnly Date { get; }

    /// <summary>Gets whether it is a refund, so its items were returned.</summary>
    public bool IsRefund { get; }

    /// <summary>Gets the total paid, or paid back.</summary>
    public Money Total { get; }

    /// <summary>Gets the items, at least one.</summary>
    public IReadOnlyList<PurchasedItem> Items => _items.AsReadOnly();

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);

    /// <summary>
    /// Records what was bought with a payment.
    /// </summary>
    /// <param name="purchase">What was bought.</param>
    /// <returns>The purchase, or why it is refused: it has no items, or an item has neither a text nor a price.</returns>
    public static Result<Purchase, PurchaseError> Record(NewPurchase purchase)
    {
        if (purchase.Items.Count == 0)
        {
            return new PurchaseWithoutItemsError();
        }

        string? shop = string.IsNullOrWhiteSpace(purchase.Shop) ? null : purchase.Shop.Trim();
        Purchase recorded = new(
            PurchaseId.NewId(),
            purchase.PaymentId,
            purchase.Source,
            shop,
            shop is null ? null : MerchantKey.Of(shop),
            purchase.Date,
            purchase.IsRefund,
            purchase.Total);

        foreach (NewPurchasedItem item in purchase.Items)
        {
            PurchasedItem added = PurchasedItem.Of(recorded.Id, recorded._items.Count + 1, item);
            if (added.Text is null && added.Price is null)
            {
                return new EmptyPurchasedItemError(added.Position);
            }

            recorded._items.Add(added);
        }

        return recorded;
    }
}
