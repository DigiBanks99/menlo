using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Purchases;
using Menlo.Api.Receipts.Photos;
using Menlo.Application.Auth;
using Menlo.Application.Receipts;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.Enums;
using Menlo.Lib.Receipts.Errors;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Api.Receipts;

/// <summary>
/// What can be done with a budget year's receipts: send one, list them, get one and its photos, check one, save one as a payment, and discard one. The
/// JSON endpoints and the pages both call these.
/// </summary>
public sealed class ReceiptHandlers(
    IReceiptContext receipts,
    CurrentUser currentUser,
    TimeProvider timeProvider,
    ReceiptEvents events,
    PaymentHandlers payments,
    IPurchases purchases,
    ItemMatchingSignal matching)
{
    /// <summary>
    /// Sends a receipt of 1 to 3 photos for the year. Each photo is checked to be an image and kept as a JPEG, and the
    /// receipt waits to be read.
    /// </summary>
    public async Task<Result<ReceiptDto, ReceiptError>> SendAsync(int year, ReceiptUpload upload, CancellationToken cancellationToken)
    {
        if (upload.PhotosSent is 0 or > Receipt.MaxPhotos)
        {
            return new InvalidPhotoCountError(upload.PhotosSent);
        }

        List<byte[]> jpegs = [];
        for (int index = 0; index < upload.Photos.Count; index++)
        {
            if (ReceiptPhotoConverter.ToJpeg(upload.Photos[index]) is not { } jpeg)
            {
                return new UnreadablePhotoError(index + 1);
            }

            jpegs.Add(jpeg);
        }

        Result<Receipt, ReceiptError> sent = Receipt.Send(
            year,
            currentUser.Value?.UserId ?? SystemUser.Id,
            timeProvider.GetUtcNow(),
            jpegs,
            upload.BudgetView);
        if (sent.IsFailure)
        {
            return sent.Error;
        }

        receipts.Receipts.Add(sent.Value);
        await receipts.SaveChangesAsync(cancellationToken);
        events.Changed();

        return ReceiptDto.From(sent.Value, jpegs.Count);
    }

    /// <summary>
    /// Lists the year's receipts that are not yet saved or discarded, newest first.
    /// </summary>
    public async Task<IReadOnlyList<ReceiptSummaryDto>> ListAsync(int year, CancellationToken cancellationToken)
    {
        var rows = await receipts.Receipts
            .AsNoTracking()
            .Where(r => r.Year == year)
            .OrderByDescending(r => r.TakenAt)
            .Select(r => new { r.Id, r.Status, r.TakenBy, r.TakenAt, Photos = r.Photos.Count, r.BudgetView })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(r => new ReceiptSummaryDto(
                r.Id.Value, year, r.Status.ToString(), r.TakenBy.Value, r.TakenAt, r.Photos, r.BudgetView))
        ];
    }

    /// <summary>
    /// Lists every receipt that is not yet saved or discarded, whatever its year, newest first. The side rail and the
    /// receipts page show these.
    /// </summary>
    public async Task<IReadOnlyList<ReceiptSummaryDto>> ListAllAsync(CancellationToken cancellationToken)
    {
        var rows = await receipts.Receipts
            .AsNoTracking()
            .OrderByDescending(r => r.TakenAt)
            .Select(r => new { r.Id, r.Year, r.Status, r.TakenBy, r.TakenAt, Photos = r.Photos.Count, r.BudgetView })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(r => new ReceiptSummaryDto(
                r.Id.Value, r.Year, r.Status.ToString(), r.TakenBy.Value, r.TakenAt, r.Photos, r.BudgetView))
        ];
    }

    /// <summary>
    /// Lists the receipts a member can check, whatever their year: the ones that were read or couldn't be read. Never
    /// loads the photos.
    /// </summary>
    public async Task<IReadOnlyList<ReceiptToCheck>> ListToCheckAsync(CancellationToken cancellationToken)
    {
        var rows = await receipts.Receipts
            .AsNoTracking()
            .Where(r => r.Status == ReceiptStatus.ReadyToCheck || r.Status == ReceiptStatus.CouldntRead)
            .OrderBy(r => r.TakenAt)
            .Select(r => new { r.Id, r.Year, r.TakenAt, r.Reading })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(r => new ReceiptToCheck(r.Id.Value, r.Year, r.Reading?.Date ?? BudgetCalendar.Today(r.TakenAt)))];
    }

    /// <summary>
    /// Counts the receipts waiting to be checked: every one not yet saved or discarded, whatever its status or year.
    /// </summary>
    public Task<int> CountWaitingToBeCheckedAsync(CancellationToken cancellationToken) =>
        receipts.Receipts.AsNoTracking().CountAsync(cancellationToken);

    /// <summary>
    /// Gets one of the year's receipts with what was read, or null when it isn't one of them.
    /// </summary>
    public async Task<ReceiptDto?> GetAsync(int year, Guid id, CancellationToken cancellationToken)
    {
        ReceiptId receiptId = new(id);
        Receipt? receipt = await receipts.Receipts
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == receiptId && r.Year == year, cancellationToken);
        if (receipt is null)
        {
            return null;
        }

        int photos = await receipts.ReceiptPhotos.CountAsync(p => p.ReceiptId == receiptId, cancellationToken);
        return ReceiptDto.From(receipt, photos);
    }

    /// <summary>
    /// Gets photo <paramref name="position"/> (from 1) of one of the year's receipts, as JPEG bytes, or null when there
    /// is no such photo.
    /// </summary>
    public Task<byte[]?> GetPhotoAsync(int year, Guid id, int position, CancellationToken cancellationToken)
    {
        ReceiptId receiptId = new(id);
        return receipts.ReceiptPhotos
            .AsNoTracking()
            .Where(p => p.ReceiptId == receiptId
                && p.Position == position
                && receipts.Receipts.Any(r => r.Id == receiptId && r.Year == year))
            .Select(p => p.Jpeg)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Checks a receipt that has been read: the payment filled in from what was read, the fields it couldn't read and
    /// what the rules flag. Nothing is changed, and no rule blocks saving.
    /// </summary>
    /// <param name="year">The budget year the receipt belongs to.</param>
    /// <param name="id">The receipt.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The check, or why it can't be made: the year has no such receipt, or it is still waiting to be read or
    /// being read.</returns>
    public Task<Result<ReceiptCheckDto, ReceiptError>> CheckAsync(int year, Guid id, CancellationToken cancellationToken) =>
        CheckAsync(year, id, new ReceiptItemsRequest(), reading => reading.Total, ownSplits: false, cancellationToken);

    /// <summary>
    /// Checks a receipt again with the items and the total as a member corrected them. Nothing is changed.
    /// </summary>
    /// <param name="year">The budget year the receipt belongs to.</param>
    /// <param name="id">The receipt.</param>
    /// <param name="items">The items and discounts as they are now.</param>
    /// <param name="total">The payment's amount as it is now, or null when there is none.</param>
    /// <param name="ownSplits">Whether the member changed a split, so the proposed ones don't count any more.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The check, or why it can't be made: as for a first check, or the items are refused.</returns>
    public Task<Result<ReceiptCheckDto, ReceiptError>> CheckAsync(
        int year,
        Guid id,
        ReceiptItemsRequest items,
        decimal? total,
        bool ownSplits,
        CancellationToken cancellationToken) =>
        CheckAsync(
            year,
            id,
            items,
            _ => total is { } amount ? Money.Create(amount, Payment.Currency).Value : null,
            ownSplits,
            cancellationToken);

    private async Task<Result<ReceiptCheckDto, ReceiptError>> CheckAsync(
        int year,
        Guid id,
        ReceiptItemsRequest items,
        Func<ReceiptReading, Money?> totalOf,
        bool ownSplits,
        CancellationToken cancellationToken)
    {
        ReceiptId receiptId = new(id);
        Receipt? receipt = await receipts.Receipts
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == receiptId && r.Year == year, cancellationToken);
        if (receipt is null)
        {
            return new ReceiptNotFoundError(year, id);
        }

        if (!IsChecked(receipt))
        {
            return new InvalidReceiptStatusError("be checked", receipt.Status);
        }

        ReceiptReading reading = receipt.Reading ?? ReceiptReading.Empty;
        Money? total = totalOf(reading);

        return items.On(reading).Map(kept => ReceiptCheckDto.From(ReceiptCheck.Of(receipt, kept, total, ownSplits), kept, total));
    }

    /// <summary>
    /// Saves a checked receipt as a payment, through the same handler as a typed payment and so by all its rules, the
    /// duplicate warning included, keeps its items as a purchase, then deletes the receipt and its photos. The payment, the
    /// purchase and the deletion are saved together: when the payment is refused, the receipt stays. The payment's line
    /// isn't matched from its note.
    /// </summary>
    /// <param name="year">The budget year the receipt belongs to.</param>
    /// <param name="id">The receipt.</param>
    /// <param name="request">The payment as the member checked it.</param>
    /// <param name="items">The items and discounts as the member checked them.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The recorded payment, or why it is refused: the year has no such receipt, it is still waiting to be read
    /// or being read, the items or what a member said they are is refused, or the payment is refused as a typed one would be.</returns>
    public async Task<Result<PaymentDto, Error>> SaveAsPaymentAsync(
        int year,
        Guid id,
        RecordPaymentRequest request,
        ReceiptItemsRequest items,
        CancellationToken cancellationToken)
    {
        ReceiptId receiptId = new(id);
        Receipt? receipt = await receipts.Receipts
            .SingleOrDefaultAsync(r => r.Id == receiptId && r.Year == year, cancellationToken);
        if (receipt is null)
        {
            return new ReceiptNotFoundError(year, id);
        }

        if (!IsChecked(receipt))
        {
            return new InvalidReceiptStatusError("be saved as a payment", receipt.Status);
        }

        ReceiptReading reading = receipt.Reading ?? ReceiptReading.Empty;
        Result<CheckedItems, ReceiptError> kept = items.On(reading);
        if (kept.IsFailure)
        {
            return kept.Error;
        }

        Result<PaymentDto, Error> recorded = await payments.RecordAsync(year, request, cancellationToken, save: false);
        if (recorded.IsFailure)
        {
            return recorded;
        }

        receipts.Receipts.Remove(receipt);
        if (PurchaseOf(reading.Merchant, kept.Value, recorded.Value) is { } bought)
        {
            Result<PurchaseId, PurchaseError> purchase = await purchases.SaveAsync(bought, cancellationToken);
            if (purchase.IsFailure)
            {
                return purchase.Error;
            }
        }
        else
        {
            await receipts.SaveChangesAsync(cancellationToken);
        }

        events.Changed();
        matching.Ask();
        return recorded;
    }

    // The items as they were checked, with the shop, date and total as they were saved. Null when there is no item.
    private static NewPurchase? PurchaseOf(string? merchant, CheckedItems bought, PaymentDto payment)
    {
        IReadOnlyList<LandedItem> items = LandedItem.Of(
            bought,
            [.. payment.Splits.Select(split => split.LineId is { } line ? new LineId(line) : (LineId?)null)]);

        return items.Count == 0
            ? null
            : new NewPurchase(
                new PaymentId(payment.Id),
                PurchaseSource.Receipt,
                string.IsNullOrWhiteSpace(merchant) ? payment.Note : merchant,
                payment.Date,
                payment.Kind == PaymentKind.Refund,
                Money.Create(payment.Amount, Payment.Currency).Value,
                [
                    .. items.Select(landed => new NewPurchasedItem(
                        landed.Item.Description, landed.Item.Amount, landed.LineId, landed.Item.Discount, landed.Answer))
                ])
            {
                Discounts = [.. bought.Discounts.Select(discount => new PurchaseDiscount(discount.Text, discount.Amount))]
            };
    }

    private static bool IsChecked(Receipt receipt) =>
        receipt.Status is ReceiptStatus.ReadyToCheck or ReceiptStatus.CouldntRead;

    /// <summary>
    /// Discards one of the year's receipts, photos and all. Returns false when it isn't one of them.
    /// </summary>
    public async Task<bool> DiscardAsync(int year, Guid id, CancellationToken cancellationToken)
    {
        ReceiptId receiptId = new(id);
        Receipt? receipt = await receipts.Receipts
            .SingleOrDefaultAsync(r => r.Id == receiptId && r.Year == year, cancellationToken);
        if (receipt is null)
        {
            return false;
        }

        receipts.Receipts.Remove(receipt);
        await receipts.SaveChangesAsync(cancellationToken);
        events.Changed();
        return true;
    }
}
