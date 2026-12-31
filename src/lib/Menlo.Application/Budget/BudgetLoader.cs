using Menlo.Application.Budget.EntityConfigurations;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// The one way to load a year's <see cref="BudgetAggregate"/>, with everything that can change with it.
/// </summary>
public static class BudgetLoader
{
    /// <summary>
    /// Loads a year's budget with its categories, lines, payers, dated changes, planned amounts, payslips, triggers and
    /// proposals, tracked. The request's <c>DbContext</c> keeps the copy, so asking again in the same request returns
    /// the copy already loaded, with whatever has since been changed or saved in it, and queries nothing. A new request
    /// has a new <c>DbContext</c> and starts from the database: nothing is kept across requests. A home loan also gets what is
    /// recorded on its lines.
    /// </summary>
    /// <param name="context">The budget slice of the database.</param>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The year's budget, or <see langword="null"/> when the year has none.</returns>
    public static async Task<BudgetAggregate?> LoadBudgetAsync(
        this IBudgetContext context,
        int year,
        CancellationToken cancellationToken)
    {
        if (context.LoadedBudget(year) is { } loaded)
        {
            return loaded;
        }

        BudgetAggregate? budget = await context.Budgets.SingleOrDefaultAsync(budget => budget.Year == year, cancellationToken);
        if (budget is not null)
        {
            await context.ReadHomeLoanPaymentsAsync(budget, cancellationToken);
        }

        return budget;
    }

    /// <summary>
    /// Finds the copy of a year's budget this request has already loaded, without querying.
    /// </summary>
    /// <param name="context">The budget slice of the database.</param>
    /// <param name="year">The calendar year.</param>
    /// <returns>The tracked budget, or <see langword="null"/> when this request hasn't loaded the year's budget.</returns>
    public static BudgetAggregate? LoadedBudget(this IBudgetContext context, int year) =>
        context.Budgets.Local.FirstOrDefault(budget => budget.Year == year);

    /// <summary>
    /// Gets a loaded budget's version as an opaque string: PostgreSQL's <c>xmin</c> as it was when the budget was
    /// loaded, which moves whenever anything in the budget is saved.
    /// </summary>
    /// <param name="context">The budget slice of the database.</param>
    /// <param name="budget">A budget loaded through <see cref="LoadBudgetAsync"/>.</param>
    /// <returns>The version, which is only ever compared for equality.</returns>
    public static string VersionOf(this IBudgetContext context, BudgetAggregate budget) =>
        context.Entry(budget).Property<uint>(BudgetEntityTypeConfiguration.VersionProperty).CurrentValue.ToString("x", System.Globalization.CultureInfo.InvariantCulture);
}
