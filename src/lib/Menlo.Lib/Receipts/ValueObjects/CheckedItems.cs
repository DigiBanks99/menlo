using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases;
using Menlo.Lib.Receipts.Errors;

namespace Menlo.Lib.Receipts.ValueObjects;

/// <summary>
/// An item as a member checked it.
/// </summary>
/// <param name="Line">The item's text, price and discount as they are now.</param>
/// <param name="Place">Its place among the lines that were read, from 1, or <see langword="null"/> for an item the member added.</param>
/// <param name="Answer">What the member said it is, or <see langword="null"/> when they said nothing.</param>
public sealed record CheckedItem(ReceiptLine Line, int? Place, GivenAnswer? Answer = null);

/// <summary>
/// The items and discounts of a receipt as a member checked them, before the receipt is saved as a payment. An item that was
/// read stays in the split the agent proposed for it, whatever was corrected. An item that was added is unsorted.
/// </summary>
public sealed class CheckedItems
{
    /// <summary>The most items, and the most discounts, a member can keep.</summary>
    public const int MaxItems = 200;

    /// <summary>The most characters in a text that a member typed.</summary>
    public const int MaxTextLength = 200;

    private readonly ReceiptReading _reading;
    private readonly Dictionary<int, int> _splitOfPlace;

    private CheckedItems(ReceiptReading reading, IEnumerable<CheckedItem> items, IReadOnlyList<ReceiptDiscount> discounts)
    {
        _reading = reading;
        _splitOfPlace = SplitOfEachPlace(reading);
        Items = [.. items.Where(item => item.Line.HasAnything)];
        Discounts = discounts;
    }

    /// <summary>Gets the items, each with a text or a price.</summary>
    public IReadOnlyList<CheckedItem> Items { get; }

    /// <summary>Gets the discounts on the whole receipt.</summary>
    public IReadOnlyList<ReceiptDiscount> Discounts { get; }

    /// <summary>
    /// Gets the splits the agent proposed, each with what was paid for the items that are in it now. A split without items goes,
    /// and items without a split are unsorted together.
    /// </summary>
    public IReadOnlyList<ProposedSplit> Splits
    {
        get
        {
            ILookup<int?, ReceiptLine> priced = Items.Where(item => item.Line.Amount is not null).ToLookup(SplitOf, item => item.Line);
            List<(LineId? Line, CategoryId? Category, List<ReceiptLine> Items)> groups =
                [.. _reading.Splits.Select((split, index) => (split.LineId, split.CategoryId, priced[index].ToList()))];

            List<ReceiptLine> unplaced = [.. priced[null]];
            int unsorted = groups.FindIndex(group => group is { Line: null, Category: null, Items.Count: > 0 });
            if (unsorted >= 0)
            {
                groups[unsorted].Items.AddRange(unplaced);
            }
            else
            {
                groups.Add((null, null, unplaced));
            }

            return
            [
                .. groups
                    .Where(group => group.Items.Count > 0)
                    .Select(group => new ProposedSplit(group.Line, group.Category, Paid(group.Items), group.Items))
            ];
        }
    }

    /// <summary>
    /// Takes the items and discounts as they were read.
    /// </summary>
    /// <param name="reading">What was read.</param>
    public static CheckedItems Of(ReceiptReading reading) =>
        new(reading, reading.Lines.Select((line, index) => new CheckedItem(line, index + 1)), reading.Discounts);

    /// <summary>
    /// Takes the items and discounts as a member left them. An item with neither a text nor a price is left out.
    /// </summary>
    /// <param name="reading">What was read, with the splits that were proposed.</param>
    /// <param name="items">The items.</param>
    /// <param name="discounts">The discounts on the whole receipt.</param>
    /// <returns>
    /// The items, or why they are refused: there are too many, a text is too long, or an amount is below zero or can't be
    /// stored. What was read and not changed is never refused.
    /// </returns>
    public static Result<CheckedItems, ReceiptError> Of(
        ReceiptReading reading,
        IReadOnlyList<CheckedItem> items,
        IReadOnlyList<ReceiptDiscount> discounts)
    {
        if (items.Count > Math.Max(MaxItems, reading.Lines.Count) || discounts.Count > Math.Max(MaxItems, reading.Discounts.Count))
        {
            return new InvalidReceiptItemsError($"A receipt can have at most {MaxItems} items and {MaxItems} discounts.");
        }

        CheckedItem[] changed = [.. items.Where(item => !reading.Lines.Contains(item.Line))];
        ReceiptDiscount[] changedDiscounts = [.. discounts.Where(discount => !reading.Discounts.Contains(discount))];
        if (changed.Any(item => item.Line.Description?.Length > MaxTextLength) || changedDiscounts.Any(discount => discount.Text?.Length > MaxTextLength))
        {
            return new InvalidReceiptItemsError($"A text can have at most {MaxTextLength} characters.");
        }

        return changed.All(item => IsAmount(item.Line.Amount) && IsAmount(item.Line.Discount))
            && changedDiscounts.All(discount => IsAmount(discount.Amount))
            ? new CheckedItems(reading, items, discounts)
            : new InvalidReceiptItemsError("A price or discount is R0.00 or more.");
    }

    /// <summary>
    /// Works out how much more the items come to than was paid: the full prices, less all discounts, less the total. It is
    /// below zero when they come to less. An item without a price counts as 0.
    /// </summary>
    /// <param name="total">What was paid.</param>
    public decimal DifferenceFrom(Money total) =>
        Items.Sum(item => (item.Line.Amount?.Amount ?? 0m) - (item.Line.Discount?.Amount ?? 0m))
        - Discounts.Sum(discount => discount.Amount.Amount)
        - total.Amount;

    /// <summary>
    /// Gets the budget line the agent proposed for an item, or <see langword="null"/> when it proposed none.
    /// </summary>
    /// <param name="item">One of the items.</param>
    public LineId? ProposedLineOf(CheckedItem item) => SplitOf(item) is { } split ? _reading.Splits[split].LineId : null;

    private static bool IsAmount(Money? amount) => amount is not { } given || (given.Amount >= 0m && Money.IsStorable(given.Amount));

    private int? SplitOf(CheckedItem item) =>
        item.Place is { } place && _splitOfPlace.TryGetValue(place, out int split) ? split : null;

    // Two of the same item can be in different splits, so each split gives an item away once
    private static Dictionary<int, int> SplitOfEachPlace(ReceiptReading reading)
    {
        List<List<ReceiptLine>> left = [.. reading.Splits.Select(split => split.Items.ToList())];
        Dictionary<int, int> splits = [];
        for (int index = 0; index < reading.Lines.Count; index++)
        {
            int split = left.FindIndex(items => items.Remove(reading.Lines[index]));
            if (split >= 0)
            {
                splits[index + 1] = split;
            }
        }

        return splits;
    }

    private static Money Paid(List<ReceiptLine> items) =>
        items[0].Amount!.Value with { Amount = items.Sum(item => item.Paid!.Value.Amount) };
}
