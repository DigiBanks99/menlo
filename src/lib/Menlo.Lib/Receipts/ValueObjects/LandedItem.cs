using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Receipts.ValueObjects;

/// <summary>
/// An item that was read from a receipt, and the budget line it landed on when the receipt was saved as a payment.
/// </summary>
/// <param name="Item">The item, with a text or an amount.</param>
/// <param name="LineId">The budget line, or <see langword="null"/> for none.</param>
public sealed record LandedItem(ReceiptLine Item, LineId? LineId)
{
    /// <summary>
    /// Works out where each item landed: on the line of its proposed split when the payment still has a split on that line,
    /// otherwise on the payment's only line when all of it is on one line, and otherwise on none. An item with neither a
    /// text nor an amount is left out.
    /// </summary>
    /// <param name="reading">What was read, with the splits that were proposed.</param>
    /// <param name="saved">The line of each split of the saved payment, or <see langword="null"/> for an unsorted one.</param>
    public static IReadOnlyList<LandedItem> Of(ReceiptReading reading, IReadOnlyCollection<LineId?> saved)
    {
        LineId?[] targets = [.. saved.Distinct()];
        LineId? onlyLine = targets.Length == 1 ? targets[0] : null;
        List<(LineId? Line, List<ReceiptLine> Items)> proposed = [.. reading.Splits.Select(split => (split.LineId, split.Items.ToList()))];

        List<LandedItem> landed = [];
        foreach (ReceiptLine item in reading.Lines.Where(line => line.HasAnything))
        {
            // Two of the same item can be in different splits, so each split gives an item away once
            LineId? line = proposed.FirstOrDefault(split => split.Items.Remove(item)).Line;
            landed.Add(new LandedItem(item, line is not null && targets.Contains(line) ? line : onlyLine));
        }

        return landed;
    }
}
