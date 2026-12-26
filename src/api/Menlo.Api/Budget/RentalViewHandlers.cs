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
    /// <param name="proposalIds">The proposals to preview, first switched on first. None, or <see langword="null"/>,
    /// gives the stored plan. A line a proposal changes plans the previewed amount, with the stored one beside it.</param>
    /// <returns>The view, or why it can't be read: the year has no budget, there is no such rental unit, or the budget
    /// has no such proposal.</returns>
    public async Task<Result<RentalViewDto, BudgetError>> GetAsync(
        int year,
        Guid rentalUnitId,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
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

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        PlanPreview? preview = null;
        if (proposalIds is { Count: > 0 })
        {
            Result<PlanPreview, BudgetError> previewed = budget.Preview(proposalIds.Select(proposal => new ProposalId(proposal)), currentMonth);
            if (previewed.IsFailure)
            {
                return previewed.Error;
            }

            preview = previewed.Value;
        }

        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        RentalView view = RentalView.Of(year, id, budget.Lines, actuals, currentMonth, budget.TriggerMonths, preview);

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
                line.Actual,
                line.StoredPlanned,
                line.ProposalId?.Value))],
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
                month.Band.ToString(),
                month.StoredIncomePlanned,
                month.StoredExpensesPlanned,
                month.StoredProfitPlanned))]);
    }

    /// <summary>
    /// Reads a month of a rental unit's view as a table: its utility recovery lines and its shares of the costs it
    /// shares, with its profit as the net.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="rentalUnitId">The rental unit's ID.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalIds">The proposals to preview, first switched on first. None, or <see langword="null"/>,
    /// gives the stored plan.</param>
    /// <returns>The table, or why it can't be read: the month isn't a month, the year has no budget, there is no such
    /// rental unit, or the budget has no such proposal.</returns>
    public async Task<Result<MonthTableDto, BudgetError>> GetMonthAsync(
        int year,
        Guid rentalUnitId,
        int month,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        RentalUnitId id = new(rentalUnitId);
        if (!await context.RentalUnits.AsNoTracking().AnyAsync(u => u.Id == id, cancellationToken))
        {
            return new RentalUnitNotFoundError(id);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        PlanPreview? preview = null;
        if (proposalIds is { Count: > 0 })
        {
            Result<PlanPreview, BudgetError> previewed = budget.Preview(proposalIds.Select(proposal => new ProposalId(proposal)), currentMonth);
            if (previewed.IsFailure)
            {
                return previewed.Error;
            }

            preview = previewed.Value;
        }

        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        RentalView view = RentalView.Of(year, id, budget.Lines, actuals, currentMonth, budget.TriggerMonths, preview);

        return MonthTableDto.From(MonthTable.ForView(year, month, currentMonth, budget.Categories, [.. view.Lines.Select(line => line.ToViewLine())], actuals));
    }
}
