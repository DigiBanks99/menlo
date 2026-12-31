using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Api.Budget;

/// <summary>
/// Works out a payslip's cash and funds from its package. The payslip's page calls these.
/// </summary>
public sealed class PayslipPackageHandlers(IBudgetContext context, TimeProvider time)
{
    /// <summary>
    /// Works out a payslip's pay from its package, or changes the cash line and the funds of one that is.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="request">The cash line, the funds and the first package.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> SetUpAsync(
        int year,
        Guid payslipId,
        SetUpPackageRequest request,
        CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(
            context,
            year,
            payslipId,
            budget =>
            {
                Result<PackagePay, BudgetError> set = budget.SetUpPackage(
                    new PayslipId(payslipId),
                    new PackageSetup(
                        ToChoice(request.Cash),
                        [
                            .. request.Funds.Select(fund => new FundSetup(
                                ToChoice(fund.Line),
                                fund.Percentage is { } percentage ? new PercentOfPackage(percentage) : new FixedFundAmount(Rand(fund.Amount ?? 0m))))
                        ],
                        request.FirstPackage is { } first ? new TypedPackage(first.Month, Rand(first.Amount)) : null),
                    CurrentMonth);
                return set.IsSuccess ? UnitResult.Success<BudgetError>() : set.Error;
            },
            CurrentMonth,
            cancellationToken);

    /// <summary>
    /// Types the package of a real payslip for a month, or replaces the one of that month.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="request">The package.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> TypeAsync(
        int year,
        Guid payslipId,
        TypedPackageDto request,
        CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(
            context,
            year,
            payslipId,
            budget =>
            {
                Result<TypedPackage, BudgetError> typed = budget.TypePackage(new PayslipId(payslipId), request.Month, Rand(request.Amount), CurrentMonth);
                return typed.IsSuccess ? UnitResult.Success<BudgetError>() : typed.Error;
            },
            CurrentMonth,
            cancellationToken);

    /// <summary>
    /// Removes a typed package, but not the first.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="month">The month it counts from: 1 to 12, or 0 for December of the year before.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> RemoveAsync(
        int year,
        Guid payslipId,
        int month,
        CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(
            context, year, payslipId, budget => budget.RemoveTypedPackage(new PayslipId(payslipId), month, CurrentMonth), CurrentMonth, cancellationToken);

    /// <summary>
    /// Stops working out a payslip's pay, from its package or its hourly rate. Its lines keep what they plan, as typed amounts.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> StopAsync(int year, Guid payslipId, CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(context, year, payslipId, budget => budget.StopPay(new PayslipId(payslipId), CurrentMonth), CurrentMonth, cancellationToken);

    private DateOnly CurrentMonth => BudgetCalendar.CurrentMonth(time.GetUtcNow());

    private static Money Rand(decimal amount) => Money.Create(amount, PlanCalculator.Currency).Value;

    internal static PayLineChoice ToChoice(PayLineRequest line) =>
        line.LineId is { } id ? new ExistingPayLine(new LineId(id)) : new NewPayLine(line.Name, line.IsTaxed);
}
