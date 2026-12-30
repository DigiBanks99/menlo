using Menlo.Application.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// Keeps the home loan of the years after a budget in step with it: a loan year copy made starts with what the year before
/// it owes at the end of December. Nothing is saved here, so the years change in the same save.
/// </summary>
internal static class HomeLoanCarryOver
{
    /// <summary>
    /// Starts the copies of a budget's home loan again, in next year's budget and in those after it, once the loan changed.
    /// </summary>
    /// <param name="context">The budgets.</param>
    /// <param name="budget">The budget that changed.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="interestRates">The household's interest rates, when the loan was set up with them.</param>
    public static async Task CarryHomeLoanAsync(
        this IBudgetContext context,
        BudgetAggregate budget,
        DateOnly currentMonth,
        CancellationToken cancellationToken,
        IReadOnlyCollection<Dated<InterestRate>>? interestRates = null)
    {
        while (budget.HomeLoan is not null
            && await context.LoadBudgetAsync(budget.Year + 1, cancellationToken) is { } next
            && budget.CarryHomeLoanTo(next, currentMonth, interestRates))
        {
            budget = next;
        }
    }

    /// <summary>
    /// Does the same after a change to one line, when the loan works that line out.
    /// </summary>
    /// <param name="context">The budgets.</param>
    /// <param name="budget">The budget that changed.</param>
    /// <param name="lineId">The line that changed.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public static Task CarryHomeLoanAfterAsync(
        this IBudgetContext context,
        BudgetAggregate budget,
        Guid lineId,
        DateOnly currentMonth,
        CancellationToken cancellationToken) =>
        budget.HomeLoan?.WorksOut(new LineId(lineId)) == true
            ? context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken)
            : Task.CompletedTask;

    /// <summary>Reads the household's interest rates, the first date first.</summary>
    /// <param name="variables">The global variables.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    public static async Task<IReadOnlyList<Dated<InterestRate>>> InterestRatesAsync(this IGlobalVariables variables, CancellationToken cancellationToken) =>
    [
        .. (await variables.HistoryAsync(GlobalVariableKind.InterestRate, cancellationToken))
            .Select(entry => entry.Value is InterestRate rate ? new Dated<InterestRate>(rate, entry.CountsFrom) : null)
            .OfType<Dated<InterestRate>>()
            .OrderBy(rate => rate.CountsFrom)
    ];
}
