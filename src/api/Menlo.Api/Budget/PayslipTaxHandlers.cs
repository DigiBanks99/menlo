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
/// A payslip's pay in each month, and how its tax is worked out: its known taxes, and what they make of its pay. The payslip's page calls these.
/// </summary>
public sealed class PayslipTaxHandlers(IBudgetContext context, TimeProvider time)
{
    /// <summary>
    /// Reads a payslip's pay in each month, its tax lines, its known taxes, and its package or hourly rate.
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
        decimal[] netPay = PayslipNetPay.Of(budget, payslip);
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
            firstOpen <= PlanCalculator.MonthsInYear ? firstOpen : null,
            LinesOf(PayslipKind.Earning),
            LinesOf(PayslipKind.CompanyContribution),
            payslip.Package is { } package ? ToDto(budget, package) : null,
            payslip.Hourly is { } hourly ? ToDto(budget, hourly) : null);

        IReadOnlyList<LineDto> LinesOf(PayslipKind kind) =>
        [
            .. budget.Lines
                .Where(line => line.PayslipId == id && line.PayslipKind == kind && line.LineType != LineType.Event)
                .OrderBy(line => line.Name, StringComparer.OrdinalIgnoreCase)
                .Select(line => BudgetLineHandlers.ToDto(line, budget))
        ];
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
        PayslipNetPay.ChangeAsync(
            context,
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
            CurrentMonth,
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
        PayslipNetPay.ChangeAsync(context, year, payslipId, budget => budget.RemoveKnownTax(new PayslipId(payslipId), month, CurrentMonth), CurrentMonth, cancellationToken);

    private static PayslipPackageDto ToDto(BudgetAggregate budget, PackagePay package)
    {
        return new PayslipPackageDto(
            [.. package.TypedPackages.Select(typed => new TypedPackageDto(typed.Month, typed.Amount.Amount))],
            ToPayLine(budget, package.CashLineId),
            [.. package.Funds.Select(fund => new PayslipFundDto(ToPayLine(budget, fund.LineId), fund.Percentage, fund.Amount?.Amount))]);
    }

    private static PayslipHourlyDto ToDto(BudgetAggregate budget, HourlyPay hourly) => new(
        [.. hourly.Rates.Select(rate => new HourlyRateDto(rate.Month, rate.Amount.Amount))],
        ToPayLine(budget, hourly.LineId),
        hourly.Hours);

    private static PayLineDto ToPayLine(BudgetAggregate budget, LineId lineId)
    {
        Line line = budget.Lines.Single(l => l.Id == lineId);
        return new PayLineDto(lineId.Value, line.Name, line.IsTaxed, PayslipNetPay.PlannedOn(line));
    }

    private DateOnly CurrentMonth => BudgetCalendar.CurrentMonth(time.GetUtcNow());
}
