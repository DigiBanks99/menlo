using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Api.Budget;

/// <summary>
/// What a line is already used for, which decides whether it can be removed.
/// </summary>
/// <param name="HasPayments">Whether any payment was recorded against the line, Nothing this month included.</param>
/// <param name="HasFrozenPlannedAmount">Whether the line has a non-zero planned amount in a frozen month.</param>
/// <param name="HasPaymentsToKeep">Whether any payment other than Nothing this month has a split on the line. Those
/// stop the line being removed; Nothing this month is removed with it.</param>
public sealed record LineUsage(bool HasPayments, bool HasFrozenPlannedAmount, bool HasPaymentsToKeep);

/// <summary>
/// Tells what a line is used for. Payments and planned amounts are stored elsewhere than the budget, so removing a
/// line asks here.
/// </summary>
public interface ILineUsage
{
    /// <summary>
    /// Finds what a line is used for.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Whether the line has payments, or a non-zero planned amount in a frozen month.</returns>
    Task<LineUsage> OfAsync(LineId lineId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds whether any of several lines has a payment, as deleting a whole budget asks.
    /// </summary>
    /// <param name="lineIds">The lines.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Whether any of the lines has a payment.</returns>
    async Task<bool> AnyHasPaymentsAsync(IReadOnlyCollection<LineId> lineIds, CancellationToken cancellationToken)
    {
        foreach (LineId lineId in lineIds)
        {
            if ((await OfAsync(lineId, cancellationToken)).HasPayments)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Tells what a line is used for from what is stored: it has payments when any payment split is on it, and a frozen
/// planned amount when it plans a non-zero amount in a month before the current month.
/// </summary>
public sealed class StoredLineUsage(IBudgetContext context, TimeProvider time) : ILineUsage
{
    /// <inheritdoc />
    public async Task<bool> AnyHasPaymentsAsync(IReadOnlyCollection<LineId> lineIds, CancellationToken cancellationToken) =>
        await context.Payments
            .AnyAsync(payment => payment.Splits.Any(split => split.LineId != null && lineIds.Contains(split.LineId.Value)), cancellationToken);

    /// <inheritdoc />
    public async Task<LineUsage> OfAsync(LineId lineId, CancellationToken cancellationToken)
    {
        bool hasPayments = await context.Payments
            .AnyAsync(payment => payment.Splits.Any(split => split.LineId == lineId), cancellationToken);
        Money nothing = Money.Zero(Payment.Currency);
        bool hasPaymentsToKeep = hasPayments && await context.Payments
            .AnyAsync(payment => payment.Amount != nothing && payment.Splits.Any(split => split.LineId == lineId), cancellationToken);

        // The line's budget may already be loaded and tracked, as when the line is being removed; if not, read only this
        // line's planned amounts and its budget's year, not the whole budget
        var planned = context.Budgets.Local
            .Where(b => b.Lines.Any(line => line.Id == lineId))
            .Select(b => new
            {
                b.Year,
                Amounts = b.Lines.Single(line => line.Id == lineId).PlannedAmounts.ToList()
            })
            .FirstOrDefault()
            ?? await context.Budgets
            .AsNoTracking()
            .Where(b => b.Lines.Any(line => line.Id == lineId))
            .Select(b => new
            {
                b.Year,
                Amounts = b.Lines.Where(line => line.Id == lineId).SelectMany(line => line.PlannedAmounts).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        bool hasFrozenPlannedAmount = planned?.Amounts
            .Any(amount => amount.Amount.Amount != 0m
                && BudgetCalendar.StateOf(planned.Year, amount.Month, currentMonth) == BudgetMonthState.Frozen) ?? false;

        return new LineUsage(hasPayments, hasFrozenPlannedAmount, hasPaymentsToKeep);
    }
}
