using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with a budget's payslips. The JSON endpoints call these, and so will the budget page.
/// </summary>
public sealed class PayslipHandlers(IBudgetContext context, IUserContext users, ILineUsage lineUsage)
{
    /// <summary>
    /// Adds a payslip for a member to a year's budget, with its net pay.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The new payslip.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>The new payslip, or why it can't be added: the year has no budget, the name is wrong, the owner hasn't
    /// signed in, or the category isn't in the budget or has subcategories.</returns>
    public async Task<Result<PayslipDto, BudgetError>> AddAsync(
        int year,
        CreatePayslipRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UserId owner = new(request.OwnerId);
        bool signedIn = await users.Users.AsNoTracking().AnyAsync(user => user.Id == owner, cancellationToken);
        HashSet<UserId> members = signedIn ? [owner] : [];

        Result<Payslip, BudgetError> added = budget.AddPayslip(
            request.Name,
            owner,
            members,
            request.CategoryId is { } category ? new CategoryId(category) : null);
        if (added.IsFailure)
        {
            return added.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(budget, added.Value);
    }

    /// <summary>
    /// Renames a payslip of a year's budget.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="request">What to change.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>The payslip, or why it can't be changed: the year has no budget or the payslip isn't in it, or the name
    /// is wrong.</returns>
    public async Task<Result<PayslipDto, BudgetError>> UpdateAsync(
        int year,
        Guid payslipId,
        UpdatePayslipRequest request,
        CancellationToken cancellationToken,
        bool save = true)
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

        if (request.Name is not null)
        {
            Result<Payslip, BudgetError> renamed = budget.RenamePayslip(id, request.Name);
            if (renamed.IsFailure)
            {
                return renamed.Error;
            }

            if (save)
            {
                await context.SaveChangesAsync(cancellationToken);
            }
        }

        return ToDto(budget, payslip);
    }

    /// <summary>
    /// Removes a payslip, with its net pay, from a year's budget.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>Success, or why it can't be removed: the year has no budget or the payslip isn't in it, it has lines
    /// other than its net pay, or its net pay has payments or an amount planned in a frozen month.</returns>
    public async Task<UnitResult<BudgetError>> RemoveAsync(
        int year,
        Guid payslipId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return UnitResult.Failure<BudgetError>(new BudgetNotFoundError(year));
        }

        PayslipId id = new(payslipId);
        Payslip? payslip = budget.Payslips.FirstOrDefault(p => p.Id == id);
        LineUsage usage = payslip is null
            ? new LineUsage(false, false, false)
            : await lineUsage.OfAsync(payslip.NetPayLineId, cancellationToken);
        UnitResult<BudgetError> removed = budget.RemovePayslip(id, usage.HasPayments, usage.HasFrozenPlannedAmount);
        if (removed.IsSuccess && save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return removed;
    }

    /// <summary>
    /// Reads a payslip of a year's budget, with its net pay and taxable income.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The payslip, or why it can't be read: the year has no budget or the payslip isn't in it.</returns>
    public async Task<Result<PayslipDto, BudgetError>> GetAsync(
        int year,
        Guid payslipId,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        PayslipId id = new(payslipId);
        Payslip? payslip = budget.Payslips.FirstOrDefault(p => p.Id == id);

        return payslip is null ? new PayslipNotFoundError(id) : ToDto(budget, payslip);
    }

    /// <summary>
    /// Lists the payslips of a year's budget, each with the lines that are part of it.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The payslips, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<IReadOnlyList<PayslipLinesDto>?> ListAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return null;
        }

        return
        [
            .. budget.Payslips.OrderBy(payslip => payslip.Name, StringComparer.OrdinalIgnoreCase).Select(payslip => new PayslipLinesDto(
                ToDto(budget, payslip),
                [.. budget.Lines.Where(line => line.PayslipId == payslip.Id).OrderBy(line => line.Name, StringComparer.OrdinalIgnoreCase).Select(l => BudgetLineHandlers.ToDto(l, budget))]))
        ];
    }

    internal static PayslipDto ToDto(BudgetAggregate budget, Payslip payslip)
    {
        Line netPay = budget.Lines.Single(line => line.Id == payslip.NetPayLineId);
        IReadOnlyList<Money> taxable = budget.TaxableIncome(payslip.Id).Value;

        return new PayslipDto(
            payslip.Id.Value,
            payslip.OwnerId.Value,
            payslip.Name,
            BudgetLineHandlers.ToDto(netPay, budget),
            [.. netPay.PlannedAmounts.OrderBy(p => p.Month).Select(p => new PlannedMonthDto(p.Month, p.Amount.Amount))],
            [.. taxable.Select((amount, index) => new PlannedMonthDto(index + 1, amount.Amount))]);
    }
}
