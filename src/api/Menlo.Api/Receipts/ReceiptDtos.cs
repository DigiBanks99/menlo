using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;

namespace Menlo.Api.Receipts;

/// <summary>
/// A receipt in the list: who took it, when, and where it is in being read.
/// </summary>
/// <param name="Id">The receipt's id.</param>
/// <param name="Year">The budget year it belongs to.</param>
/// <param name="Status">Waiting, Reading, ReadyToCheck or CouldntRead.</param>
/// <param name="TakenBy">The member who took the photos.</param>
/// <param name="TakenAt">When they were sent.</param>
/// <param name="Photos">How many photos it has; fetch each from <c>photos/{n}</c>, from 1.</param>
/// <param name="BudgetView">The budget view it was sent from, to go back to on Close.</param>
public sealed record ReceiptSummaryDto(
    Guid Id,
    int Year,
    string Status,
    Guid TakenBy,
    DateTimeOffset TakenAt,
    int Photos,
    string? BudgetView);

/// <summary>
/// A receipt a member can check into a payment.
/// </summary>
/// <param name="Id">The receipt's id.</param>
/// <param name="Year">The budget year it belongs to.</param>
/// <param name="Day">The date read from it, or the day its photos were sent when no date was read.</param>
public sealed record ReceiptToCheck(Guid Id, int Year, DateOnly Day);

/// <summary>
/// One receipt, with what the agent read from it.
/// </summary>
/// <param name="Id">The receipt's id.</param>
/// <param name="Year">The budget year it belongs to.</param>
/// <param name="Status">Waiting, Reading, ReadyToCheck or CouldntRead.</param>
/// <param name="TakenBy">The member who took the photos.</param>
/// <param name="TakenAt">When they were sent.</param>
/// <param name="Photos">How many photos it has; fetch each from <c>photos/{n}</c>, from 1.</param>
/// <param name="BudgetView">The budget view it was sent from, to go back to on Close.</param>
/// <param name="Attempts">How many reads ran out of time.</param>
/// <param name="Reading">What the agent read, or null until it has been read.</param>
public sealed record ReceiptDto(
    Guid Id,
    int Year,
    string Status,
    Guid TakenBy,
    DateTimeOffset TakenAt,
    int Photos,
    string? BudgetView,
    int Attempts,
    ReceiptReadingDto? Reading)
{
    internal static ReceiptDto From(Receipt receipt, int photos) => new(
        receipt.Id.Value,
        receipt.Year,
        receipt.Status.ToString(),
        receipt.TakenBy.Value,
        receipt.TakenAt,
        photos,
        receipt.BudgetView,
        receipt.Attempts,
        ReceiptReadingDto.From(receipt.Reading));
}

/// <summary>
/// What the agent read from a receipt. Every field may be empty.
/// </summary>
public sealed record ReceiptReadingDto(
    ReceiptMoneyDto? Total,
    DateOnly? Date,
    string? Merchant,
    bool? IsRefund,
    IReadOnlyList<ReceiptLineDto> Lines,
    int? UnreadLines,
    bool? SawMoreThanOneTotal,
    IReadOnlyList<ProposedSplitDto> ProposedSplits)
{
    internal static ReceiptReadingDto? From(ReceiptReading? reading) => reading is null
        ? null
        : new(
            ReceiptMoneyDto.From(reading.Total),
            reading.Date,
            reading.Merchant,
            reading.IsRefund,
            [.. reading.Lines.Select(line => new ReceiptLineDto(line.Description, ReceiptMoneyDto.From(line.Amount)))],
            reading.UnreadLines,
            reading.SawMoreThanOneTotal,
            [.. reading.Splits.Select(ProposedSplitDto.From)]);
}

/// <summary>
/// A split the agent proposes: some of the read items on a budget line, or unsorted on a category. A member can change
/// it when checking the receipt.
/// </summary>
/// <param name="LineId">The budget line, or null for an unsorted split.</param>
/// <param name="CategoryId">The category of an unsorted split, or null when none is named.</param>
/// <param name="Amount">The sum of its items.</param>
/// <param name="Items">The read items in it.</param>
public sealed record ProposedSplitDto(Guid? LineId, Guid? CategoryId, ReceiptMoneyDto Amount, IReadOnlyList<ReceiptLineDto> Items)
{
    internal static ProposedSplitDto From(ProposedSplit split) => new(
        split.LineId?.Value,
        split.CategoryId?.Value,
        ReceiptMoneyDto.From(split.Amount)!,
        [.. split.Items.Select(line => new ReceiptLineDto(line.Description, ReceiptMoneyDto.From(line.Amount)))]);
}

/// <summary>
/// One line item read from a receipt. Either part may be empty.
/// </summary>
public sealed record ReceiptLineDto(string? Description, ReceiptMoneyDto? Amount);

/// <summary>
/// An amount read from a receipt.
/// </summary>
public sealed record ReceiptMoneyDto(decimal Amount, string Currency)
{
    internal static ReceiptMoneyDto? From(Money? money) =>
        money is { } value ? new ReceiptMoneyDto(value.Amount, value.Currency) : null;
}

/// <summary>
/// A receipt checked: the payment filled in from what was read, the fields it couldn't read, and what the rules flag.
/// None of the rules blocks saving.
/// </summary>
/// <param name="Payment">The payment filled in, for a member to change and save.</param>
/// <param name="CouldntRead">The form fields the reading left empty, <c>amount</c>, <c>date</c> or <c>note</c>. A
/// receipt that couldn't be read has all three.</param>
/// <param name="Messages">What doesn't add up or stand right, in plain words.</param>
public sealed record ReceiptCheckDto(
    FilledInPaymentDto Payment,
    IReadOnlyList<string> CouldntRead,
    IReadOnlyList<string> Messages)
{
    internal static ReceiptCheckDto From(ReceiptCheck check) => new(
        FilledInPaymentDto.From(check.Payment),
        [.. check.CouldntRead.Select(field => field switch
        {
            ReceiptFormField.Amount => "amount",
            ReceiptFormField.Date => "date",
            _ => "note"
        })],
        check.Messages);
}

/// <summary>
/// The payment a receipt fills in. It has the shape of <see cref="Budget.RecordPaymentRequest"/>, so a page can
/// change it and send it back to save, but the date and amount are empty when they couldn't be read.
/// </summary>
/// <param name="Kind">A refund when the slip is one, otherwise an expense payment.</param>
/// <param name="Date">The date on the slip.</param>
/// <param name="Amount">The slip's total in rands.</param>
/// <param name="MemberId">The member who took the photos.</param>
/// <param name="Note">The merchant.</param>
/// <param name="Splits">The proposed splits. One may be unsorted with neither a line nor a category, for the member to
/// place.</param>
public sealed record FilledInPaymentDto(
    PaymentKind Kind,
    DateOnly? Date,
    decimal? Amount,
    Guid MemberId,
    string? Note,
    IReadOnlyList<FilledInSplitDto> Splits)
{
    internal static FilledInPaymentDto From(FilledInPayment payment) => new(
        payment.Kind,
        payment.Date,
        payment.Amount?.Amount,
        payment.Member.Value,
        payment.Note,
        [.. payment.Splits.Select(split => new FilledInSplitDto(
            split.LineId?.Value,
            split.CategoryId?.Value,
            split.Amount.Amount,
            [.. split.Items.Select(item => new ReceiptLineDto(item.Description, ReceiptMoneyDto.From(item.Amount)))]))]);
}

/// <summary>
/// A proposed split of the filled-in payment.
/// </summary>
/// <param name="LineId">The budget line, or null for an unsorted split.</param>
/// <param name="CategoryId">The category of an unsorted split, or null when none is named.</param>
/// <param name="Amount">The split's amount in rands.</param>
/// <param name="Items">The read items in it. The difference from the total has none.</param>
public sealed record FilledInSplitDto(Guid? LineId, Guid? CategoryId, decimal Amount, IReadOnlyList<ReceiptLineDto> Items);
