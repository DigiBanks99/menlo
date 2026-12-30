using Menlo.AI.Interfaces;
using Menlo.Api.Budget;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Receipts;

/// <summary>
/// Proposes the splits for a receipt that has just been read: it offers the year's lines and categories to
/// <see cref="IReceiptItemMapper"/>, then groups the read items by where they were placed. It never saves anything,
/// and the agent never saves a payment: a member checks the proposal first.
/// </summary>
/// <remarks>
/// Lines offered are the year's expense lines, with their category path: a slip is a purchase or a refund, and both
/// land on expense lines. Categories offered are the lowest-level ones, for an item no line fits. If the budget has
/// nothing to offer, or the model can't be reached, times out or fails, every item is unsorted, on no category, and
/// the receipt is still ready to check.
/// </remarks>
public sealed class ReceiptSplitProposer(IBudgetContext budgets, IReceiptItemMapper mapper, ILogger<ReceiptSplitProposer> logger)
{
    /// <summary>
    /// Returns <paramref name="reading"/> with its proposed splits.
    /// </summary>
    /// <param name="year">The budget year the receipt belongs to.</param>
    /// <param name="reading">What was read.</param>
    /// <param name="cancellationToken">Cancelled when Menlo stops; failing or timing out the model isn't.</param>
    public async Task<ReceiptReading> ProposeAsync(int year, ReceiptReading reading, CancellationToken cancellationToken)
    {
        List<ReceiptLine> items = [.. reading.Lines.Where(line => line.Amount is not null)];
        if (items.Count == 0)
        {
            return reading;
        }

        IReadOnlyList<ItemPlacement> placements;
        try
        {
            (IReadOnlyList<LineOption> lines, IReadOnlyList<CategoryOption> categories) = await OptionsAsync(year, cancellationToken);
            placements = await mapper.MapAsync(reading.Merchant, items, lines, categories, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.MappingItemsFailed(ex);
            placements = [.. items.Select(_ => ItemPlacement.Unsorted)];
        }

        return reading with { Splits = ProposedSplit.Group(items, placements) };
    }

    private async Task<(IReadOnlyList<LineOption> Lines, IReadOnlyList<CategoryOption> Categories)> OptionsAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await budgets.Budgets
            .AsNoTracking()
            .Include(b => b.Categories)
            .Include(b => b.Lines)
            .AsSplitQuery()
            .FirstOrDefaultAsync(b => b.Year == year, cancellationToken);

        return budget is null
            ? ([], [])
            : (LineOptions.LinesOf(budget, line => line.Direction == LineDirection.Expense), LineOptions.CategoriesOf(budget));
    }
}

internal static partial class ReceiptSplitLog
{
    [LoggerMessage(LogLevel.Warning, "Mapping the items of a receipt to budget lines failed. Leaving every item unsorted.")]
    public static partial void MappingItemsFailed(this ILogger logger, Exception exception);
}
