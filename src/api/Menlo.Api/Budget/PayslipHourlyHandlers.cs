using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Api.Budget;

/// <summary>
/// Works out a payslip's pay from an hourly rate and the hours of each month. The payslip's page calls these.
/// </summary>
public sealed class PayslipHourlyHandlers(IBudgetContext context, TimeProvider time)
{
    /// <summary>
    /// Works out a payslip's pay from an hourly rate, or changes the line of one that is.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="request">The line, the first rate and the hours of every month.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> SetUpAsync(
        int year,
        Guid payslipId,
        SetUpHourlyRequest request,
        CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(
            context,
            year,
            payslipId,
            budget =>
            {
                Result<HourlyPay, BudgetError> set = budget.SetUpHourlyPay(
                    new PayslipId(payslipId),
                    new HourlySetup(
                        PayslipPackageHandlers.ToChoice(request.Line),
                        request.FirstRate is { } first ? new HourlyRate(first.Month, Rand(first.Amount)) : null,
                        request.Hours),
                    CurrentMonth);
                return set.IsSuccess ? UnitResult.Success<BudgetError>() : set.Error;
            },
            CurrentMonth,
            cancellationToken);

    /// <summary>
    /// Types the hourly rate of a real payslip for a month, or replaces the one of that month.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="request">The rate.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> TypeRateAsync(
        int year,
        Guid payslipId,
        HourlyRateDto request,
        CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(
            context,
            year,
            payslipId,
            budget =>
            {
                Result<HourlyRate, BudgetError> typed = budget.TypeHourlyRate(new PayslipId(payslipId), request.Month, Rand(request.Amount), CurrentMonth);
                return typed.IsSuccess ? UnitResult.Success<BudgetError>() : typed.Error;
            },
            CurrentMonth,
            cancellationToken);

    /// <summary>
    /// Removes a typed hourly rate, but not the first.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="month">The month it counts from: 1 to 12, or 0 for December of the year before.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> RemoveRateAsync(
        int year,
        Guid payslipId,
        int month,
        CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(
            context, year, payslipId, budget => budget.RemoveHourlyRate(new PayslipId(payslipId), month, CurrentMonth), CurrentMonth, cancellationToken);

    /// <summary>
    /// Saves the hours that are paid in some months. A frozen month keeps its hours.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="payslipId">The payslip's ID.</param>
    /// <param name="hours">The hours by month, from 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What it did to the net pay, or no value when that stays as it was, or why it was refused.</returns>
    public Task<Result<Maybe<NetPayChangeDto>, BudgetError>> SaveHoursAsync(
        int year,
        Guid payslipId,
        IReadOnlyDictionary<int, decimal> hours,
        CancellationToken cancellationToken) =>
        PayslipNetPay.ChangeAsync(
            context,
            year,
            payslipId,
            budget =>
            {
                Result<HourlyPay, BudgetError> saved = budget.SetPaidHours(new PayslipId(payslipId), hours, CurrentMonth);
                return saved.IsSuccess ? UnitResult.Success<BudgetError>() : saved.Error;
            },
            CurrentMonth,
            cancellationToken);

    private DateOnly CurrentMonth => BudgetCalendar.CurrentMonth(time.GetUtcNow());

    private static Money Rand(decimal amount) => Money.Create(amount, PlanCalculator.Currency).Value;
}
