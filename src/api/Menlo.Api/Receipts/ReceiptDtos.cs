using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.Errors;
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
/// <param name="Total">The total paid, or refunded.</param>
/// <param name="Date">The date on the receipt.</param>
/// <param name="Merchant">Who was paid.</param>
/// <param name="IsRefund">Whether it is a refund.</param>
/// <param name="Lines">The line items, in the receipt's order.</param>
/// <param name="UnreadLines">How many lines were seen but couldn't be read.</param>
/// <param name="SawMoreThanOneTotal">Whether more than one total was seen.</param>
/// <param name="ProposedSplits">The items grouped onto budget lines, or left unsorted.</param>
/// <param name="Discounts">The discounts on the whole receipt.</param>
/// <param name="Difference">How much more the items come to than was paid, in rands, less when it is below zero, or null when
/// the total wasn't read.</param>
public sealed record ReceiptReadingDto(
    ReceiptMoneyDto? Total,
    DateOnly? Date,
    string? Merchant,
    bool? IsRefund,
    IReadOnlyList<ReceiptLineDto> Lines,
    int? UnreadLines,
    bool? SawMoreThanOneTotal,
    IReadOnlyList<ProposedSplitDto> ProposedSplits,
    IReadOnlyList<ReceiptDiscountDto> Discounts,
    decimal? Difference)
{
    internal static ReceiptReadingDto? From(ReceiptReading? reading) => reading is null
        ? null
        : new(
            ReceiptMoneyDto.From(reading.Total),
            reading.Date,
            reading.Merchant,
            reading.IsRefund,
            [.. reading.Lines.Select(ReceiptLineDto.From)],
            reading.UnreadLines,
            reading.SawMoreThanOneTotal,
            [.. reading.Splits.Select(ProposedSplitDto.From)],
            [.. reading.Discounts.Select(ReceiptDiscountDto.From)],
            reading.Difference);
}

/// <summary>
/// A split the agent proposes: some of the read items on a budget line, or unsorted on a category. A member can change
/// it when checking the receipt.
/// </summary>
/// <param name="LineId">The budget line, or null for an unsorted split.</param>
/// <param name="CategoryId">The category of an unsorted split, or null when none is named.</param>
/// <param name="Amount">What was paid for its items together.</param>
/// <param name="Items">The read items in it.</param>
public sealed record ProposedSplitDto(Guid? LineId, Guid? CategoryId, ReceiptMoneyDto Amount, IReadOnlyList<ReceiptLineDto> Items)
{
    internal static ProposedSplitDto From(ProposedSplit split) => new(
        split.LineId?.Value,
        split.CategoryId?.Value,
        ReceiptMoneyDto.From(split.Amount)!,
        [.. split.Items.Select(ReceiptLineDto.From)]);
}

/// <summary>
/// One line item read from a receipt. Either part may be empty.
/// </summary>
/// <param name="Description">What the line is for.</param>
/// <param name="Amount">The line's full price.</param>
/// <param name="Discount">The discount on this line, as a positive amount, or null when it has none.</param>
public sealed record ReceiptLineDto(string? Description, ReceiptMoneyDto? Amount, ReceiptMoneyDto? Discount = null)
{
    internal static ReceiptLineDto From(ReceiptLine line) =>
        new(line.Description, ReceiptMoneyDto.From(line.Amount), ReceiptMoneyDto.From(line.Discount));
}

/// <summary>
/// A discount on the whole receipt.
/// </summary>
/// <param name="Text">What the receipt calls it, or null when that wasn't read.</param>
/// <param name="Amount">How much was taken off, as a positive amount.</param>
public sealed record ReceiptDiscountDto(string? Text, ReceiptMoneyDto Amount)
{
    internal static ReceiptDiscountDto From(ReceiptDiscount discount) => new(discount.Text, ReceiptMoneyDto.From(discount.Amount)!);
}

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
/// <param name="Discounts">The discounts on the whole receipt.</param>
/// <param name="SharedDiscount">How much of them was taken off the splits, each its share, in rands, or null when nothing was.</param>
/// <param name="Difference">How much more the items come to than was paid, in rands, less when it is below zero, or null when
/// there is no total.</param>
public sealed record ReceiptCheckDto(
    FilledInPaymentDto Payment,
    IReadOnlyList<string> CouldntRead,
    IReadOnlyList<string> Messages,
    IReadOnlyList<ReceiptDiscountDto> Discounts,
    decimal? SharedDiscount,
    decimal? Difference)
{
    internal static ReceiptCheckDto From(ReceiptCheck check, CheckedItems items, Money? total) => new(
        FilledInPaymentDto.From(check.Payment),
        [.. check.CouldntRead.Select(field => field switch
        {
            ReceiptFormField.Amount => "amount",
            ReceiptFormField.Date => "date",
            _ => "note"
        })],
        check.Messages,
        [.. items.Discounts.Select(ReceiptDiscountDto.From)],
        check.SharedDiscount?.Amount,
        total is { } paid ? items.DifferenceFrom(paid) : null);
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
            [.. split.Items.Select(ReceiptLineDto.From)]))]);
}

/// <summary>
/// A proposed split of the filled-in payment.
/// </summary>
/// <param name="LineId">The budget line, or null for an unsorted split.</param>
/// <param name="CategoryId">The category of an unsorted split, or null when none is named.</param>
/// <param name="Amount">The split's amount in rands.</param>
/// <param name="Items">The read items in it. The difference from the total has none.</param>
public sealed record FilledInSplitDto(Guid? LineId, Guid? CategoryId, decimal Amount, IReadOnlyList<ReceiptLineDto> Items);

/// <summary>
/// The body that saves a checked receipt: the payment, in the shape of <see cref="RecordPaymentRequest"/>, and what was bought.
/// </summary>
/// <param name="Kind">Whether it is an expense payment, an income payment or a refund.</param>
/// <param name="Date">The date of the payment. Its year must be the budget's year.</param>
/// <param name="Amount">The payment's amount in rands, above R0. It is the sum of the splits.</param>
/// <param name="MemberId">The household member who made or received it. Left out, it is the signed-in member.</param>
/// <param name="Note">An optional note, such as the merchant, at most 500 characters.</param>
/// <param name="Splits">One or more splits that add up to the amount.</param>
/// <param name="SaveAnyway">Saves although another payment of the same kind and amount is already recorded on the date.</param>
/// <param name="Items">The items as they were checked. Left out, they are the ones that were read.</param>
/// <param name="Discounts">The discounts on the whole receipt as they were checked. Left out, they are the ones that were read.</param>
public sealed record SaveReceiptRequest(
    PaymentKind? Kind,
    DateOnly Date,
    decimal Amount,
    Guid? MemberId,
    string? Note,
    IReadOnlyList<PaymentSplitRequest>? Splits,
    bool SaveAnyway = false,
    IReadOnlyList<ReceiptItemRequest>? Items = null,
    IReadOnlyList<ReceiptDiscountRequest>? Discounts = null)
{
    internal RecordPaymentRequest Payment => new(Kind, Date, Amount, MemberId, Note, Splits, SaveAnyway);

    internal ReceiptItemsRequest Checked => new(Items, Discounts);
}

/// <summary>
/// The items and discounts of a receipt as a member checked them.
/// </summary>
/// <param name="Items">The items, or null for the ones that were read.</param>
/// <param name="Discounts">The discounts on the whole receipt, or null for the ones that were read.</param>
public sealed record ReceiptItemsRequest(IReadOnlyList<ReceiptItemRequest>? Items = null, IReadOnlyList<ReceiptDiscountRequest>? Discounts = null)
{
    internal bool HasAnswers => Items?.Any(item => item.Answer is not null) == true;

    internal Result<CheckedItems, ReceiptError> On(ReceiptReading reading) => Items?.Any(item => item.Answer is { IsOneAnswer: false }) == true
        ? new InvalidReceiptItemsError("An answer is a product, the name of a new product with at most one group, or not a product.")
        : CheckedItems.Of(
            reading,
            Items is null
                ? CheckedItems.Of(reading).Items
                : [.. Items.Select(item => new CheckedItem(new ReceiptLine(item.Text, Rands(item.Price), Rands(item.Discount)), item.ReadAs, item.Answer?.Given))],
            Discounts is null
                ? reading.Discounts
                : [.. Discounts.Select(discount => new ReceiptDiscount(discount.Text, Rands(discount.Amount)!.Value))]);

    private static Money? Rands(decimal? amount) => amount is { } value ? Money.Create(value, Payment.Currency).Value : null;
}

/// <summary>
/// An item as a member checked it. One with neither a text nor a price is left out.
/// </summary>
/// <param name="Text">The text, at most 200 characters.</param>
/// <param name="Price">The full price in rands, from R0.00.</param>
/// <param name="Discount">The discount on this item in rands, as a positive amount, or null when it has none.</param>
/// <param name="ReadAs">Its place in the reading's <c>lines</c>, from 1, or null for an item that was added.</param>
/// <param name="Answer">What it is, or null to sort it later.</param>
public sealed record ReceiptItemRequest(
    string? Text,
    decimal? Price,
    decimal? Discount = null,
    int? ReadAs = null,
    ReceiptItemAnswerRequest? Answer = null);

/// <summary>
/// What a member says an item is: a product Menlo has, a new one by its name, or not a product. It is one of the three.
/// </summary>
/// <param name="ProductId">The product.</param>
/// <param name="Name">The name of a new product. One that exists already uses that product.</param>
/// <param name="GroupId">The group of the new product, or null.</param>
/// <param name="NewGroup">The name of a new group for the new product, instead of a group that is there, or null.</param>
/// <param name="NotAProduct">Whether it isn't a product.</param>
public sealed record ReceiptItemAnswerRequest(
    Guid? ProductId = null,
    string? Name = null,
    Guid? GroupId = null,
    string? NewGroup = null,
    bool NotAProduct = false)
{
    internal bool IsOneAnswer => (ProductId, Name, NotAProduct) switch
    {
        (null, not null, false) => GroupId is null || NewGroup is null,
        (not null, null, false) or (null, null, true) => GroupId is null && NewGroup is null,
        _ => false
    };

    internal GivenAnswer Given => NotAProduct
        ? new NotAProduct()
        : ProductId is { } product
            ? new ProductId(product)
            : new NewProduct(Name, GroupId is { } group ? new ProductGroupId(group) : null, NewGroup);
}

/// <summary>
/// A discount on the whole receipt as a member checked it.
/// </summary>
/// <param name="Text">What the receipt calls it, or null when that isn't known.</param>
/// <param name="Amount">How much was taken off in rands, as a positive amount.</param>
public sealed record ReceiptDiscountRequest(string? Text, decimal Amount);
