using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What a line is already used for, which decides whether it can be removed.
/// </summary>
/// <param name="HasPayments">Whether any payment was recorded against the line.</param>
/// <param name="HasFrozenPlannedAmount">Whether the line has a non-zero planned amount in a frozen month.</param>
public sealed record LineUsage(bool HasPayments, bool HasFrozenPlannedAmount);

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
}

/// <summary>
/// Tells what a line is used for from what is stored: it has payments when any payment split is on it, and a frozen
/// planned amount when it plans a non-zero amount in a month before the current month.
/// </summary>
public sealed class StoredLineUsage(IBudgetContext context, TimeProvider time) : ILineUsage
{
    /// <inheritdoc />
    public async Task<LineUsage> OfAsync(LineId lineId, CancellationToken cancellationToken)
    {
        bool hasPayments = await context.Payments
            .AnyAsync(payment => payment.Splits.Any(split => split.LineId == lineId), cancellationToken);

        BudgetAggregate? budget = await context.Budgets
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Lines.Any(line => line.Id == lineId), cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        bool hasFrozenPlannedAmount = budget?.Lines
            .FirstOrDefault(line => line.Id == lineId)?.PlannedAmounts
            .Any(planned => planned.Amount.Amount != 0m
                && BudgetCalendar.StateOf(budget.Year, planned.Month, currentMonth) == BudgetMonthState.Frozen) ?? false;

        return new LineUsage(hasPayments, hasFrozenPlannedAmount);
    }
}
