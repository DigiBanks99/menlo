using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using System.Globalization;

namespace Menlo.Lib.Receipts.ValueObjects;

/// <summary>
/// A field of the payment form that a receipt fills in.
/// </summary>
public enum ReceiptFormField
{
    /// <summary>The payment's amount, from the slip's total.</summary>
    Amount = 1,

    /// <summary>The payment's date.</summary>
    Date = 2,

    /// <summary>The payment's note, from the merchant.</summary>
    Note = 3
}

/// <summary>
/// The payment a receipt fills in for a member to check. Fields the agent couldn't read are empty.
/// </summary>
/// <param name="Kind">A refund when the slip is one, otherwise an expense payment.</param>
/// <param name="Date">The date on the slip, or null when it wasn't read.</param>
/// <param name="Amount">The slip's total, or null when it wasn't read.</param>
/// <param name="Member">Who took the photos.</param>
/// <param name="Note">The merchant, or null when it wasn't read.</param>
/// <param name="Splits">The proposed splits, with any difference from the total on an unsorted split.</param>
public sealed record FilledInPayment(
    PaymentKind Kind,
    DateOnly? Date,
    Money? Amount,
    UserId Member,
    string? Note,
    IReadOnlyList<ProposedSplit> Splits);

/// <summary>
/// What checking a receipt works out: the payment filled in from what was read, the fields it couldn't read, and what
/// the rules flag. No rule blocks saving.
/// </summary>
/// <param name="Payment">The payment filled in.</param>
/// <param name="CouldntRead">The fields the reading left empty, in form order.</param>
/// <param name="Messages">What doesn't add up or stand right, in plain words.</param>
public sealed record ReceiptCheck(FilledInPayment Payment, IReadOnlyList<ReceiptFormField> CouldntRead, IReadOnlyList<string> Messages)
{
    private const int DateToleranceInMonths = 1;

    /// <summary>
    /// Checks a receipt that has been read. A receipt that couldn't be read gives an empty payment with every field
    /// marked. It works from the reading alone: no model is asked.
    /// </summary>
    /// <param name="receipt">The receipt.</param>
    public static ReceiptCheck Of(Receipt receipt)
    {
        ReceiptReading reading = receipt.Reading ?? ReceiptReading.Empty;
        Money? total = reading.Total;
        DateOnly? date = reading.Date;
        string? note = string.IsNullOrWhiteSpace(reading.Merchant) ? null : reading.Merchant.Trim();

        List<ProposedSplit> splits = [.. reading.Splits];
        List<string> messages = [];

        if (reading.SawMoreThanOneTotal == true)
        {
            messages.Add("This photo may hold more than one slip");
        }

        if (total is { } slipTotal)
        {
            decimal itemsTotal = splits.Sum(split => split.Amount.Amount);
            if (splits.Count == 0)
            {
                // Nothing was read to split: the whole total waits to be sorted
                splits.Add(new ProposedSplit(null, null, slipTotal, []));
            }
            else if (itemsTotal != slipTotal.Amount)
            {
                messages.Add($"The items add up to {FixedAndEventJudge.FormatRand(itemsTotal)}, the slip says {FixedAndEventJudge.FormatRand(slipTotal.Amount)}");
                if (slipTotal.Amount > itemsTotal)
                {
                    splits.Add(new ProposedSplit(null, null, Money.Create(slipTotal.Amount - itemsTotal, slipTotal.Currency).Value, []));
                }
            }
        }

        if (date is { } slipDate && IsMoreThanAMonthFromTheDayTaken(slipDate, receipt.TakenAt))
        {
            messages.Add(
                $"The date, {slipDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}, is more than a month from the day the photo was taken");
        }

        decimal unsorted = splits.Where(split => split.IsUnsorted).Sum(split => split.Amount.Amount);
        if (unsorted > 0)
        {
            messages.Add($"{FixedAndEventJudge.FormatRand(unsorted)} not sorted");
        }

        List<ReceiptFormField> couldntRead = [];
        if (total is null)
        {
            couldntRead.Add(ReceiptFormField.Amount);
        }

        if (date is null)
        {
            couldntRead.Add(ReceiptFormField.Date);
        }

        if (note is null)
        {
            couldntRead.Add(ReceiptFormField.Note);
        }

        FilledInPayment payment = new(
            reading.IsRefund == true ? PaymentKind.Refund : PaymentKind.ExpensePayment,
            date,
            total,
            receipt.TakenBy,
            note,
            splits);
        return new ReceiptCheck(payment, couldntRead, messages);
    }

    private static bool IsMoreThanAMonthFromTheDayTaken(DateOnly date, DateTimeOffset takenAt)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(takenAt, BudgetCalendar.Zone);
        DateOnly taken = DateOnly.FromDateTime(local.DateTime);
        return date < taken.AddMonths(-DateToleranceInMonths) || date > taken.AddMonths(DateToleranceInMonths);
    }
}
