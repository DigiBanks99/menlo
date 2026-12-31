using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Purchases;

namespace Menlo.Lib.Receipts.ValueObjects;

/// <summary>
/// An item of a receipt, and the budget line it landed on when the receipt was saved as a payment.
/// </summary>
/// <param name="Item">The item, with a text or an amount.</param>
/// <param name="LineId">The budget line, or <see langword="null"/> for none.</param>
/// <param name="Answer">What the member said it is, or <see langword="null"/> when they said nothing.</param>
public sealed record LandedItem(ReceiptLine Item, LineId? LineId, GivenAnswer? Answer = null)
{
    /// <summary>
    /// Works out where each item landed: on the line of its proposed split when the payment still has a split on that line,
    /// otherwise on the payment's only line when all of it is on one line, and otherwise on none.
    /// </summary>
    /// <param name="items">The items as they were checked.</param>
    /// <param name="saved">The line of each split of the saved payment, or <see langword="null"/> for an unsorted one.</param>
    public static IReadOnlyList<LandedItem> Of(CheckedItems items, IReadOnlyCollection<LineId?> saved)
    {
        LineId?[] targets = [.. saved.Distinct()];
        LineId? onlyLine = targets.Length == 1 ? targets[0] : null;

        return
        [
            .. items.Items.Select(item => new LandedItem(
                item.Line,
                items.ProposedLineOf(item) is { } line && targets.Contains(line) ? line : onlyLine,
                item.Answer))
        ];
    }
}
