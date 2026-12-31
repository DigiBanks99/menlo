using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Application.Purchases;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Api.Purchases;

/// <summary>
/// What can be read of the purchases: one of them, and the one of a payment. The JSON endpoint and the page call these.
/// </summary>
public sealed class PurchaseHandlers(IPurchaseContext context, IPurchases purchases, PaymentHandlers payments)
{
    /// <summary>
    /// Gets a purchase with its items, or null when there is no such purchase.
    /// </summary>
    public async Task<PurchaseDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        PurchaseId purchaseId = new(id);
        Purchase? found = await context.Purchases
            .AsNoTracking()
            .SingleOrDefaultAsync(purchase => purchase.Id == purchaseId, cancellationToken);

        return found is null ? null : await DtoOfAsync(found, cancellationToken);
    }

    /// <summary>
    /// Gets what was bought with one of a year's payments.
    /// </summary>
    /// <param name="year">The calendar year of the budget the payment is in.</param>
    /// <param name="paymentId">The payment.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The purchase, or why there is none: the year has no budget or payment, or the payment's items aren't known.</returns>
    public async Task<Result<PurchaseDto, Error>> OfPaymentAsync(int year, Guid paymentId, CancellationToken cancellationToken)
    {
        Result<PaymentDto, Error> payment = await payments.GetAsync(year, paymentId, cancellationToken);
        if (payment.IsFailure)
        {
            return payment.Error;
        }

        return await purchases.OfPaymentAsync(new PaymentId(paymentId), cancellationToken) is { } found
            ? await DtoOfAsync(found, cancellationToken)
            : new ItemsNotKnownError(paymentId);
    }

    private async Task<PurchaseDto> DtoOfAsync(Purchase purchase, CancellationToken cancellationToken) =>
        PurchaseDto.From(purchase, await purchases.AnswersOfAsync(purchase.Id, cancellationToken));
}
