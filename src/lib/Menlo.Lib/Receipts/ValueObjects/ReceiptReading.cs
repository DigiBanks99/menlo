using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Receipts.ValueObjects;

/// <summary>
/// What the agent read from a receipt's photos, kept for a member to check. Every field may be empty: the agent
/// leaves out what it couldn't read rather than guess.
/// </summary>
/// <param name="Total">The total paid, or refunded.</param>
/// <param name="Date">The date on the slip.</param>
/// <param name="Merchant">Who was paid.</param>
/// <param name="IsRefund">Whether the slip is a refund.</param>
/// <param name="Lines">The line items it could read, in the slip's order.</param>
/// <param name="UnreadLines">The number of lines it saw but couldn't read.</param>
/// <param name="SawMoreThanOneTotal">Whether it saw more than one total on the slip.</param>
public sealed record ReceiptReading(
    Money? Total,
    DateOnly? Date,
    string? Merchant,
    bool? IsRefund,
    IReadOnlyList<ReceiptLine> Lines,
    int? UnreadLines,
    bool? SawMoreThanOneTotal)
{
    /// <summary>
    /// Gets the splits the agent proposes from the items: each line item grouped onto a budget line, or left
    /// unsorted. Empty until the items have been mapped, or when there are none.
    /// </summary>
    public IReadOnlyList<ProposedSplit> Splits { get; init; } = [];

    /// <summary>
    /// Gets the discounts on the whole receipt. A discount on one item is on its <see cref="ReceiptLine"/> instead.
    /// </summary>
    public IReadOnlyList<ReceiptDiscount> Discounts { get; init; } = [];

    /// <summary>
    /// Gets how much more the items come to than was paid: the full prices, less all discounts, less the total. It is below
    /// zero when they come to less, and <see langword="null"/> when the total wasn't read. An item without a price counts as 0.
    /// </summary>
    public decimal? Difference => Total is { } total ? FullPrice - DiscountsTogether - total.Amount : null;

    private decimal FullPrice => Lines.Sum(line => line.Amount?.Amount ?? 0m);

    private decimal DiscountsTogether =>
        Lines.Sum(line => line.Discount?.Amount ?? 0m) + Discounts.Sum(discount => discount.Amount.Amount);

    /// <summary>
    /// Drops the discounts when they were already in the prices: the full prices alone equal the total, and with the discounts
    /// they don't.
    /// </summary>
    /// <returns>The reading without its discounts, or as it was.</returns>
    public ReceiptReading WithoutDiscountsAlreadyInThePrices() =>
        Total is { } total && FullPrice == total.Amount && DiscountsTogether != 0m
            ? this with { Lines = [.. Lines.Select(line => line with { Discount = null })], Discounts = [] }
            : this;

    /// <summary>
    /// Gets a reading with nothing in it.
    /// </summary>
    public static ReceiptReading Empty { get; } = new(null, null, null, null, [], null, null);

    /// <summary>
    /// Gets whether the reading holds anything a member could check: a total, a date, a merchant or a line.
    /// </summary>
    public bool HasAnythingUsable =>
        Total is not null
        || Date is not null
        || !string.IsNullOrWhiteSpace(Merchant)
        || Lines.Any(line => line.HasAnything);
}

/// <summary>
/// One line item read from a receipt. Either part may be empty.
/// </summary>
/// <param name="Description">What the line is for.</param>
/// <param name="Amount">The line's full price.</param>
/// <param name="Discount">The discount on this line, as a positive amount, or <see langword="null"/> when it has none.</param>
public sealed record ReceiptLine(string? Description, Money? Amount, Money? Discount = null)
{
    /// <summary>
    /// Gets what was paid for the line: its full price less its discount. <see langword="null"/> when the price wasn't read.
    /// </summary>
    public Money? Paid => Amount is { } amount ? amount with { Amount = amount.Amount - (Discount?.Amount ?? 0m) } : null;

    /// <summary>
    /// Gets whether anything of the line was read.
    /// </summary>
    public bool HasAnything => Amount is not null || !string.IsNullOrWhiteSpace(Description);
}
