using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// How a payslip's tax is worked out: its known taxes, and what they make of its pay. The payslip's page calls these.
/// </summary>
public sealed class PayslipTaxHandlers(IBudgetContext context, TimeProvider time)
{
    /// <summary>
    /// Reads a payslip's pay in each month, its tax lines and its known taxes.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The payslip's page, or why it can't be read: the year has no budget or the payslip isn't in it.</returns>
    public async Task<Result<PayslipPayDto, BudgetError>> GetAsync(int year, Guid payslipId, CancellationToken cancellationToken)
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

        IReadOnlyList<Money> taxable = budget.TaxableIncome(id).Value;
        List<Line> taxLines =
        [
            .. budget.Lines
                .Where(line => line.PayslipId == id && line.PayslipKind == PayslipKind.Tax)
                .OrderBy(line => line.Name, StringComparer.OrdinalIgnoreCase)
        ];
        decimal[] netPay = NetPayOf(budget, payslip);
        int firstOpen = BudgetCalendar.FirstOpenMonth(year, CurrentMonth);

        return new PayslipPayDto(
            PayslipHandlers.ToDto(budget, payslip),
            [.. taxLines.Select(line => BudgetLineHandlers.ToDto(line, budget))],
            payslip.KnownTaxLineId?.Value,
            [.. payslip.KnownTaxes.OrderBy(k => k.Month).Select(k => new KnownTaxDto(k.Month, k.Tax.Amount, k.TaxableIncome.Amount, k.TopRate))],
            [
                .. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => new PayslipMonthDto(
                    month,
                    taxable[month - 1].Amount,
                    taxLines.Sum(line => line.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m),
                    netPay[month - 1]))
            ],
            firstOpen <= PlanCalculator.MonthsInYear ? firstOpen : null);
    }

    /// <summary>
    /// Reads what the payslip planned as taxable income in December of the year before, when that year's budget has the
    /// payslip this one was copied from.
    /// </summary>
    /// <param name="year">The calendar year of the payslip's budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The amount in rand, or <see langword="null"/> when there is none.</returns>
    public async Task<decimal?> DecemberBeforeAsync(int year, Guid payslipId, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        LineId? netPayId = budget?.Payslips.FirstOrDefault(p => p.Id == new PayslipId(payslipId))?.NetPayLineId;
        LineId? copiedFrom = budget?.Lines.FirstOrDefault(line => line.Id == netPayId)?.CopiedFromLineId;
        if (copiedFrom is null || await context.LoadBudgetAsync(year - 1, cancellationToken) is not { } before)
        {
            return null;
        }

        return before.Payslips.FirstOrDefault(p => p.NetPayLineId == copiedFrom) is { } payslip
            ? before.TaxableIncome(payslip.Id).Value[^1].Amount
            : null;
    }

    /// <summary>
    /// Gives a payslip a known tax, or replaces the one from the same month.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="request">The known tax.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> SetAsync(
        int year,
        Guid payslipId,
        SetKnownTaxRequest request,
        CancellationToken cancellationToken) =>
        ChangeAsync(
            year,
            payslipId,
            budget =>
            {
                Result<KnownTax, BudgetError> set = budget.SetKnownTax(
                    new PayslipId(payslipId),
                    request.Month,
                    Money.Create(request.Tax, PlanCalculator.Currency).Value,
                    Money.Create(request.TaxableIncome, PlanCalculator.Currency).Value,
                    request.TopRate,
                    request.LineId is { } line ? new LineId(line) : null,
                    CurrentMonth);
                return set.IsSuccess ? UnitResult.Success<BudgetError>() : set.Error;
            },
            cancellationToken);

    /// <summary>
    /// Removes a payslip's known tax from a month.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="month">The month it is from: 1 to 12, or 0 for December of the year before.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> RemoveAsync(
        int year,
        Guid payslipId,
        int month,
        CancellationToken cancellationToken) =>
        ChangeAsync(year, payslipId, budget => budget.RemoveKnownTax(new PayslipId(payslipId), month, CurrentMonth), cancellationToken);

    private DateOnly CurrentMonth => BudgetCalendar.CurrentMonth(time.GetUtcNow());

    private async Task<Result<Maybe<NetPayChangeDto>, BudgetError>> ChangeAsync(
        int year,
        Guid payslipId,
        Func<BudgetAggregate, UnitResult<BudgetError>> change,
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

        decimal[] before = NetPayOf(budget, payslip);
        UnitResult<BudgetError> changed = change(budget);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await context.SaveChangesAsync(cancellationToken);

        decimal[] after = NetPayOf(budget, payslip);
        for (int i = 0; i < after.Length; i++)
        {
            if (after[i] != before[i])
            {
                return Maybe.From(new NetPayChangeDto(i + 1, after[i], after[i] - before[i]));
            }
        }

        return Maybe<NetPayChangeDto>.None;
    }

    private static decimal[] NetPayOf(BudgetAggregate budget, Payslip payslip)
    {
        Line netPay = budget.Lines.Single(line => line.Id == payslip.NetPayLineId);
        return
        [
            .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                .Select(month => netPay.PlannedAmounts.FirstOrDefault(p => p.Month == month)?.Amount.Amount ?? 0m)
        ];
    }
}
