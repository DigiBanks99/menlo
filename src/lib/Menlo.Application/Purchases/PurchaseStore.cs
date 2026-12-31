using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// What was bought, kept in the database.
/// </summary>
/// <param name="context">Where the purchases are.</param>
internal sealed class PurchaseStore(IPurchaseContext context) : IPurchases
{
    /// <inheritdoc />
    public Result<PurchaseId, PurchaseError> Record(NewPurchase purchase)
    {
        Result<Purchase, PurchaseError> recorded = Purchase.Record(purchase);
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        context.Purchases.Add(recorded.Value);
        return recorded.Value.Id;
    }

    /// <inheritdoc />
    public Task<Purchase?> OfPaymentAsync(PaymentId paymentId, CancellationToken cancellationToken) =>
        context.Purchases.AsNoTracking().SingleOrDefaultAsync(purchase => purchase.PaymentId == paymentId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<PaymentId, ItemCount>> CountItemsAsync(
        IReadOnlyCollection<PaymentId> paymentIds,
        CancellationToken cancellationToken)
    {
        if (paymentIds.Count == 0)
        {
            return new Dictionary<PaymentId, ItemCount>();
        }

        return await context.Purchases
            .AsNoTracking()
            .Where(purchase => paymentIds.Contains(purchase.PaymentId))
            .ToDictionaryAsync(
                purchase => purchase.PaymentId,
                purchase => new ItemCount(purchase.Id, purchase.Items.Count, purchase.Difference),
                cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<int, SortedItem>> AnswersOfAsync(PurchaseId purchaseId, CancellationToken cancellationToken) =>
        await context.ItemMatches
            .AsNoTracking()
            .Where(match => match.PurchaseId == purchaseId)
            .LeftJoin(context.Products, match => match.ProductId, product => product.Id, (match, product) => new { match.Position, match.Origin, Product = product })
            .ToDictionaryAsync(match => match.Position, match => new SortedItem(ItemSorting.AnswerOf(match.Product), match.Origin), cancellationToken);
}
