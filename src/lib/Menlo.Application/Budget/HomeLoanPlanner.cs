using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// Plans the home loan again when something other than the plan changes what is owed: a payment on one of its lines, a
/// withdrawal, or a month that passed. It also plans the copies of the loan in the years after. It saves nothing itself,
/// except in the nightly run, so the plan is saved with what changed it. One is made for each request, and it remembers
/// what the repayment was before the request's first change.
/// </summary>
/// <param name="context">The budgets and their payments.</param>
/// <param name="time">The clock, which says what month it is.</param>
public sealed class HomeLoanPlanner(IBudgetContext context, TimeProvider time)
{
    private readonly SortedDictionary<int, (BudgetAggregate Budget, IReadOnlyList<HomeLoanMonth> Before)> _changed = [];

    private DateOnly CurrentMonth => BudgetCalendar.CurrentMonth(time.GetUtcNow());

    /// <summary>
    /// Plans a budget's home loan again after a payment was recorded, changed, sorted or removed. It is part of the budget's
    /// change from then on, so of two people who change the budget at once the second is refused.
    /// </summary>
    /// <param name="budget">The budget of the payment's year.</param>
    /// <param name="lines">The lines the payment is on, or was on before the change.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task AfterPaymentAsync(BudgetAggregate budget, IEnumerable<LineId?> lines, CancellationToken cancellationToken)
    {
        if (budget.HomeLoan is not { } loan || !lines.OfType<LineId>().Any(loan.CountsPaymentsOn))
        {
            return;
        }

        await RememberAsync(budget, cancellationToken);
        await context.ReadHomeLoanPaymentsAsync(budget, cancellationToken);
        budget.PlanHomeLoan(CurrentMonth);
        context.Entry(budget).ComplexProperty(b => b.AuditInfo).Property(audit => audit.ModifiedAt).IsModified = true;
        await context.CarryHomeLoanAsync(budget, CurrentMonth, cancellationToken);
    }

    /// <summary>
    /// Adds a withdrawal to a budget's home loan and plans it again.
    /// </summary>
    /// <param name="budget">The budget.</param>
    /// <param name="date">The day it was drawn.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or what <see cref="BudgetAggregate.AddHomeLoanWithdrawal"/> refuses.</returns>
    public Task<UnitResult<BudgetError>> WithdrawAsync(BudgetAggregate budget, DateOnly date, Money amount, CancellationToken cancellationToken) =>
        ChangeAsync(budget, () => budget.AddHomeLoanWithdrawal(date, amount, BudgetCalendar.Today(time.GetUtcNow())), cancellationToken);

    /// <summary>
    /// Removes a withdrawal from a budget's home loan and plans it again.
    /// </summary>
    /// <param name="budget">The budget.</param>
    /// <param name="withdrawalId">The withdrawal.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or what <see cref="BudgetAggregate.RemoveHomeLoanWithdrawal"/> refuses.</returns>
    public Task<UnitResult<BudgetError>> RemoveWithdrawalAsync(BudgetAggregate budget, HomeLoanWithdrawalId withdrawalId, CancellationToken cancellationToken) =>
        ChangeAsync(budget, () => budget.RemoveHomeLoanWithdrawal(withdrawalId, CurrentMonth), cancellationToken);

    /// <summary>
    /// Plans the home loan that was just set up from what is already recorded on its lines.
    /// </summary>
    /// <param name="budget">The budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task AfterSetUpAsync(BudgetAggregate budget, CancellationToken cancellationToken)
    {
        await context.ReadHomeLoanPaymentsAsync(budget, cancellationToken);
        budget.PlanHomeLoan(CurrentMonth);
    }

    /// <summary>
    /// Plans a year's home loan again because time passed: an extra payment that was planned for a month that is over, and
    /// wasn't made, no longer counts. A loan that year copy made starts again from last year's first. It saves, and when
    /// nothing changed nothing is written.
    /// </summary>
    /// <param name="year">The current year.</param>
    /// <param name="cancellationToken">A token to cancel the run.</param>
    public async Task PlanAgainAsync(int year, CancellationToken cancellationToken)
    {
        if (await context.LoadBudgetAsync(year, cancellationToken) is not { HomeLoan: { } loan } budget)
        {
            return;
        }

        if (loan.IsCarriedOver && await context.LoadBudgetAsync(year - 1, cancellationToken) is { } last)
        {
            last.CarryHomeLoanTo(budget, CurrentMonth);
        }

        budget.PlanHomeLoan(CurrentMonth);
        await context.CarryHomeLoanAsync(budget, CurrentMonth, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Adds to a message what this request's changes did to the home loan's repayment, such as "Payment recorded. Your home
    /// loan repayment is planned at R 9 784 from July. That is R 200 a month less."
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The message, with the sentence when the repayment changed in whole rand.</returns>
    public string AndRepayment(string message)
    {
        HomeLoanRepaymentChange? change = _changed.Values
            .Select(changed => changed.Budget.HomeLoanRepaymentChangeSince(changed.Before, CurrentMonth))
            .FirstOrDefault(found => found is not null);

        return change is not null && PlanSentences.Repayment(change, CurrentMonth.Year) is { } sentence ? $"{message} {sentence}" : message;
    }

    private async Task<UnitResult<BudgetError>> ChangeAsync<T>(BudgetAggregate budget, Func<Result<T, BudgetError>> change, CancellationToken cancellationToken) =>
        await ChangeAsync(budget, () => change() is { IsFailure: true } refused ? refused.Error : UnitResult.Success<BudgetError>(), cancellationToken);

    private async Task<UnitResult<BudgetError>> ChangeAsync(BudgetAggregate budget, Func<UnitResult<BudgetError>> change, CancellationToken cancellationToken)
    {
        await RememberAsync(budget, cancellationToken);
        UnitResult<BudgetError> changed = change();
        if (changed.IsSuccess)
        {
            await context.CarryHomeLoanAsync(budget, CurrentMonth, cancellationToken);
        }

        return changed;
    }

    // What the loan was before the request's first change, in this budget and in the copies of the years after it
    private async Task RememberAsync(BudgetAggregate budget, CancellationToken cancellationToken)
    {
        BudgetAggregate? next = budget;
        do
        {
            _changed.TryAdd(next.Year, (next, next.HomeLoanMonths(CurrentMonth)));
            next = await context.LoadBudgetAsync(next.Year + 1, cancellationToken);
        }
        while (next?.HomeLoan is { IsCarriedOver: true });
    }
}
