using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// Gives a budget's home loan what is recorded on its lines, which it needs to work out what is owed.
/// </summary>
internal static class HomeLoanPaymentsQuery
{
    /// <summary>
    /// Reads the payments on the home loan's lines into the budget. A payment that this request added, changed or removed
    /// counts as it is now, also before it is saved. Without a home loan nothing is read.
    /// </summary>
    /// <param name="context">The budget slice of the database.</param>
    /// <param name="budget">The budget.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public static async Task ReadHomeLoanPaymentsAsync(this IBudgetContext context, BudgetAggregate budget, CancellationToken cancellationToken)
    {
        if (budget.HomeLoan is not { } loan)
        {
            return;
        }

        LineId interest = loan.InterestLineId;
        LineId capital = loan.CapitalLineId;
        LineId extra = loan.ExtraPaymentsLineId ?? interest;
        List<Payment> stored = await context.Payments
            .AsNoTracking()
            .Where(payment => payment.BudgetId == budget.Id
                && payment.Splits.Any(split => split.LineId == interest || split.LineId == capital || split.LineId == extra))
            .ToListAsync(cancellationToken);

        List<EntityEntry<Payment>> tracked = [.. context.Entry(budget).Context.ChangeTracker.Entries<Payment>()];
        HashSet<PaymentId> known = [.. tracked.Select(entry => entry.Entity.Id)];

        budget.ReadHomeLoanPayments(
        [
            .. stored.Where(payment => !known.Contains(payment.Id)),
            .. tracked
                .Where(entry => entry.State != EntityState.Deleted && entry.Entity.BudgetId == budget.Id)
                .Select(entry => entry.Entity)
        ]);
    }
}
