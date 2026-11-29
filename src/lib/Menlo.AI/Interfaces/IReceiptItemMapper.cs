using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;

namespace Menlo.AI.Interfaces;

/// <summary>
/// A budget line the mapper may put an item on.
/// </summary>
/// <param name="Id">The line's id.</param>
/// <param name="Path">Its category path and name, such as "Home / Utilities / Water".</param>
public sealed record LineOption(LineId Id, string Path);

/// <summary>
/// A lowest-level category the mapper may leave an item unsorted on.
/// </summary>
/// <param name="Id">The category's id.</param>
/// <param name="Path">Its path, such as "Home / Utilities".</param>
public sealed record CategoryOption(CategoryId Id, string Path);

/// <summary>
/// Maps the items read from a receipt onto a budget year's lines with the chat model: one short text call, with
/// the reply limited by a JSON schema to the lines and categories offered, or "unsorted". Only the item
/// descriptions, the merchant and the lines' and categories' names go to the model, never the amounts or the photos.
/// </summary>
/// <remarks>
/// It goes through <see cref="IModelGate"/>, and <c>Menlo:AI:MappingTimeout</c> starts once the call is through the
/// gate. Any exception other than the ones below means the model could not be reached or failed to answer.
/// </remarks>
public interface IReceiptItemMapper
{
    /// <summary>
    /// Maps each item to a line, or leaves it unsorted. Items it can't place, and a reply that can't be understood,
    /// come back unsorted, not as an error.
    /// </summary>
    /// <param name="merchant">Who was paid, if read.</param>
    /// <param name="items">The items to place, in order.</param>
    /// <param name="lines">The lines it may choose from.</param>
    /// <param name="categories">The lowest-level categories it may name for an item it can't place on a line.</param>
    /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
    /// <returns>One placement per item, in the same order.</returns>
    /// <exception cref="TimeoutException">The model did not answer within <c>Menlo:AI:MappingTimeout</c>.</exception>
    Task<IReadOnlyList<ItemPlacement>> MapAsync(
        string? merchant,
        IReadOnlyList<ReceiptLine> items,
        IReadOnlyList<LineOption> lines,
        IReadOnlyList<CategoryOption> categories,
        CancellationToken cancellationToken = default);
}
