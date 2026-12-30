using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Receipts.ValueObjects;

/// <summary>
/// Where the agent would put one read item: on a budget line, or unsorted, on a lowest-level category when it names
/// one and otherwise on nothing, left for the member.
/// </summary>
/// <param name="LineId">The budget line, or null when the item is unsorted.</param>
/// <param name="CategoryId">The category an unsorted item belongs in, or null.</param>
public readonly record struct ItemPlacement(LineId? LineId, CategoryId? CategoryId)
{
    /// <summary>Gets a placement that is unsorted and names no category.</summary>
    public static ItemPlacement Unsorted => default;
}

/// <summary>
/// A split the agent proposes for a receipt: some of the read items grouped onto one budget line, or unsorted on a
/// category. Its amount is what was paid for its items, so after their own discounts. A member can change it before saving the payment.
/// </summary>
/// <param name="LineId">The budget line, or null for an unsorted split.</param>
/// <param name="CategoryId">The category of an unsorted split, or null when none is named.</param>
/// <param name="Amount">What was paid for the items together.</param>
/// <param name="Items">The read items in the split, in the slip's order.</param>
public sealed record ProposedSplit(LineId? LineId, CategoryId? CategoryId, Money Amount, IReadOnlyList<ReceiptLine> Items)
{
    /// <summary>Gets whether the split sits on a category, or nothing, instead of a line.</summary>
    public bool IsUnsorted => LineId is null;

    /// <summary>
    /// Groups the read items into proposed splits: one per line, and one per category for the items left unsorted
    /// (one more for those with no category). Items without an amount can't add to a split and are left out; an item
    /// the placements don't cover counts as unsorted. Splits on lines come first, in the order the slip first names
    /// them.
    /// </summary>
    /// <param name="items">The items read from the slip, in order.</param>
    /// <param name="placements">Where each item goes, in the same order as <paramref name="items"/>.</param>
    public static IReadOnlyList<ProposedSplit> Group(IReadOnlyList<ReceiptLine> items, IReadOnlyList<ItemPlacement> placements)
    {
        List<((LineId? Line, CategoryId? Category) Key, List<ReceiptLine> Items)> groups = [];
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index].Amount is null)
            {
                continue;
            }

            ItemPlacement placement = index < placements.Count ? placements[index] : ItemPlacement.Unsorted;
            (LineId? Line, CategoryId? Category) key = placement.LineId is { } line ? (line, null) : (null, placement.CategoryId);
            int position = groups.FindIndex(group => group.Key.Equals(key));
            if (position < 0)
            {
                groups.Add((key, [items[index]]));
            }
            else
            {
                groups[position].Items.Add(items[index]);
            }
        }

        return
        [
            .. groups
                .OrderBy(group => group.Key.Line is null)
                .Select(group => new ProposedSplit(group.Key.Line, group.Key.Category, Sum(group.Items), group.Items))
        ];
    }

    private static Money Sum(List<ReceiptLine> items) =>
        Money.Create(items.Sum(item => item.Paid!.Value.Amount), items[0].Amount!.Value.Currency).Value;
}
