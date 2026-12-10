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
/// What can be read of a rental unit's rental profit for a tax year. The JSON endpoint calls this, and so will the
/// rental view's page.
/// </summary>
public sealed class RentalTaxYearHandlers(IBudgetContext context, TimeProvider time)
{
    /// <summary>
    /// Reads a rental unit's rental profit for a tax year, March of the start year to February of the next.
    /// </summary>
    /// <param name="rentalUnitId">The rental unit's ID.</param>
    /// <param name="startYear">The calendar year the tax year starts in.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The report, or why it can't be read: the start year has no budget, or there is no such rental
    /// unit.</returns>
    public async Task<Result<RentalTaxYearDto, BudgetError>> GetAsync(Guid rentalUnitId, int startYear, CancellationToken cancellationToken)
    {
        int nextYear = startYear + 1;
        List<BudgetAggregate> budgets = await context.Budgets.AsNoTracking()
            .Where(b => b.Year == startYear || b.Year == nextYear)
            .ToListAsync(cancellationToken);
        BudgetAggregate? first = budgets.Find(b => b.Year == startYear);
        if (first is null)
        {
            return new BudgetNotFoundError(startYear);
        }

        RentalUnitId id = new(rentalUnitId);
        RentalUnit? unit = await context.RentalUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (unit is null)
        {
            return new RentalUnitNotFoundError(id);
        }

        BudgetAggregate? second = budgets.Find(b => b.Year == nextYear);
        RentalTaxYearReport report = RentalTaxYearReport.Of(
            startYear,
            id,
            new TaxYearBudget(first.Year, first.Lines, await context.ReadActualsAsync(first.Id, cancellationToken), first.TriggerMonths),
            second is null ? null : new TaxYearBudget(second.Year, second.Lines, await context.ReadActualsAsync(second.Id, cancellationToken), second.TriggerMonths),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));

        return new RentalTaxYearDto(
            startYear,
            unit.Id.Value,
            unit.Name,
            [.. report.Months.Select(m => new RentalTaxYearMonthDto(m.Year, m.Month, m.Profit, m.Label.ToString()))],
            report.Total);
    }
}
