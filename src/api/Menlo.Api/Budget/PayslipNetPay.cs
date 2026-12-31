using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// Changes how a payslip's pay is worked out, and says what that did to its net pay.
/// </summary>
internal static class PayslipNetPay
{
    /// <summary>
    /// Makes a change to a payslip and saves it.
    /// </summary>
    /// <param name="context">The budgets.</param>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="change">The change.</param>
    /// <param name="currentMonth">The current month, as its first day.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public static async Task<Result<Maybe<NetPayChangeDto>, BudgetError>> ChangeAsync(
        IBudgetContext context,
        int year,
        Guid payslipId,
        Func<BudgetAggregate, UnitResult<BudgetError>> change,
        DateOnly currentMonth,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        PayslipId id = new(payslipId);
        Payslip? payslip = budget.Payslips.FirstOrDefault(p => p.Id == id);
        if (payslip is null)
        {
            return new PayslipNotFoundError(id);
        }

        decimal[] before = Of(budget, payslip);
        UnitResult<BudgetError> changed = change(budget);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        decimal[] after = Of(budget, payslip);
        for (int i = 0; i < after.Length; i++)
        {
            if (after[i] != before[i])
            {
                return Maybe.From(new NetPayChangeDto(i + 1, after[i], after[i] - before[i], after.Sum(), after.Sum() - before.Sum()));
            }
        }

        return Maybe<NetPayChangeDto>.None;
    }

    /// <summary>What a payslip's net pay plans in each of the twelve months, January first.</summary>
    public static decimal[] Of(BudgetAggregate budget, Payslip payslip) =>
        PlannedOn(budget.Lines.Single(line => line.Id == payslip.NetPayLineId));

    /// <summary>What a line plans in each of the twelve months, January first.</summary>
    public static decimal[] PlannedOn(Line line) =>
    [
        .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
            .Select(month => line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)
    ];
}
