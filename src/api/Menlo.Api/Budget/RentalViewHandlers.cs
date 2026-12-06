using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be read of a rental unit's view of a budget year. The JSON endpoint calls this, and so will the budget
/// page.
/// </summary>
public sealed class RentalViewHandlers(IBudgetContext context, TimeProvider time)
{
    /// <summary>
    /// Reads a rental unit's view of a year: per month, its utility recovery income less its rental shares of
    /// expenses, planned, actual and judged.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="rentalUnitId">The rental unit's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The view, or why it can't be read: the year has no budget, or there is no such rental unit.</returns>
    public async Task<Result<RentalViewDto, BudgetError>> GetAsync(int year, Guid rentalUnitId, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        RentalUnitId id = new(rentalUnitId);
        RentalUnit? unit = await context.RentalUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (unit is null)
        {
            return new RentalUnitNotFoundError(id);
        }

        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        RentalView view = RentalView.Of(year, id, budget.Lines, actuals, BudgetCalendar.CurrentMonth(time.GetUtcNow()));

        return new RentalViewDto(
            year,
            unit.Id.Value,
            unit.Name,
            [.. view.Lines.Select(line => new RentalViewLineDto(
                line.LineId.Value,
                line.Name,
                line.CategoryId.Value,
                line.Direction.ToString(),
                line.Planned,
                line.Actual))],
            [.. view.Months.Select(month => new RentalViewMonthDto(
                month.Month,
                month.State.ToString(),
                month.IncomePlanned,
                month.IncomeActual,
                month.ExpensesPlanned,
                month.ExpensesActual,
                month.ProfitPlanned,
                month.ProfitActual,
                month.Variance,
                month.Band.ToString()))]);
    }
}
