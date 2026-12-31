using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// What was bought, kept in the database.
/// </summary>
/// <param name="context">Where the purchases are.</param>
/// <param name="sorting">Sorts the items that come with an answer.</param>
internal sealed class PurchaseStore(IPurchaseContext context, ItemSorting sorting) : IPurchases
{
    /// <inheritdoc />
    public async Task<Result<PurchaseId, PurchaseError>> SaveAsync(NewPurchase purchase, CancellationToken cancellationToken)
    {
        Result<Purchase, PurchaseError> recorded = Purchase.Record(purchase);
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        GivenAnswer?[] given = [.. purchase.Items.Select(item => item.Answer)];
        context.Purchases.Add(recorded.Value);
        for (int attempt = 1; ; attempt++)
        {
            Result<IReadOnlyList<object>, PurchaseError> answers = await sorting.AnswersWithAsync(recorded.Value, given, cancellationToken);
            if (answers.IsFailure)
            {
                return answers.Error;
            }

            foreach (object entity in answers.Value)
            {
                context.Entry(entity).State = EntityState.Added;
            }

            if (await context.TrySaveAsync(answers.Value, attempt, cancellationToken))
            {
                return recorded.Value.Id;
            }
        }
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
    public async Task<IReadOnlyDictionary<int, ItemAnswer>> AnswersOfAsync(PurchaseId purchaseId, CancellationToken cancellationToken) =>
        await context.ItemMatches
            .AsNoTracking()
            .Where(match => match.PurchaseId == purchaseId)
            .LeftJoin(context.Products, match => match.ProductId, product => product.Id, (match, product) => new { match.Position, Product = product })
            .ToDictionaryAsync(match => match.Position, match => ItemSorting.AnswerOf(match.Product), cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, ItemAnswer>> KnownAsync(string? shop, IReadOnlyCollection<string> texts, CancellationToken cancellationToken)
    {
        MerchantKey? shopKey = string.IsNullOrWhiteSpace(shop) ? null : MerchantKey.Of(shop.Trim());
        Dictionary<string, SpellingKey> keys = texts
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Distinct()
            .ToDictionary(text => text, text => SpellingKey.Of(shopKey, text));
        IReadOnlyDictionary<SpellingKey, ItemAnswer> known = await sorting.AnswersOfAsync(keys.Values, cancellationToken);

        return keys.Where(pair => known.ContainsKey(pair.Value)).ToDictionary(pair => pair.Key, pair => known[pair.Value]);
    }
}
