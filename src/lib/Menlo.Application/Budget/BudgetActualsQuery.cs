using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Budget;

/// <summary>
/// The one query behind a budget's actuals: its payments' splits, read in a single round trip and added up by
/// <see cref="Actuals"/>.
/// </summary>
public static class BudgetActualsQuery
{
    /// <summary>
    /// Reads what a budget's payments add up to.
    /// </summary>
    /// <param name="context">The budget slice of the database.</param>
    /// <param name="budgetId">The budget whose payments to read.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public static async Task<Actuals> ReadActualsAsync(
        this IBudgetContext context,
        BudgetId budgetId,
        CancellationToken cancellationToken)
    {
        var rows = await context.Payments
            .AsNoTracking()
            .Where(payment => payment.BudgetId == budgetId)
            .SelectMany(payment => payment.Splits, (payment, split) => new
            {
                payment.Kind,
                payment.Date,
                split.LineId,
                split.CategoryId,
                split.Amount
            })
            .ToListAsync(cancellationToken);

        return Actuals.From(rows.Select(row => new ActualSplit(row.Kind, row.Date.Month, row.LineId, row.CategoryId, row.Amount.Amount)));
    }

    /// <summary>
    /// Reads what a budget's payments add up to for the household and for each member who made or received them.
    /// </summary>
    /// <param name="context">The budget slice of the database.</param>
    /// <param name="budgetId">The budget whose payments to read.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public static async Task<MemberActuals> ReadMemberActualsAsync(
        this IBudgetContext context,
        BudgetId budgetId,
        CancellationToken cancellationToken)
    {
        var rows = await context.Payments
            .AsNoTracking()
            .Where(payment => payment.BudgetId == budgetId)
            .SelectMany(payment => payment.Splits, (payment, split) => new
            {
                payment.MemberId,
                payment.Kind,
                payment.Date,
                split.LineId,
                split.CategoryId,
                split.Amount
            })
            .ToListAsync(cancellationToken);

        return MemberActuals.From(rows.Select(row => new MemberSplit(
            row.MemberId,
            new ActualSplit(row.Kind, row.Date.Month, row.LineId, row.CategoryId, row.Amount.Amount))));
    }
}
