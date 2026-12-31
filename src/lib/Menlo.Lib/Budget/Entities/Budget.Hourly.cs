using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The hourly rates of the budget's payslips. A payslip with one has its pay worked out from it and the hours of each month.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Works out a payslip's pay from an hourly rate, or changes the line of one that is. Each month plans its hours × the
    /// latest typed rate at or before it. Months before the first typed rate keep what they plan. A line taken for the pay
    /// loses its percentage and its typed changes from the current month on, and stops following inflation; amounts for a
    /// single month stay and win. A line that is left keeps what it plans, as typed amounts. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="setup">The line, the first rate and the hours of every month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The hourly pay, or why it was refused: the payslip isn't in the budget or has a package, the rate, its month
    /// or the hours are wrong, or the line can't be used.</returns>
    public Result<HourlyPay, BudgetError> SetUpHourlyPay(PayslipId payslipId, HourlySetup setup, DateOnly currentMonth)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return new PayslipNotFoundError(payslipId);
        }

        if (payslip.Package is not null)
        {
            return new PayAlreadyWorkedOutError(payslipId, "The payslip's pay is worked out from its package. Stop working it out before you set up an hourly rate.");
        }

        HourlyPay? before = payslip.Hourly;
        if (before is null && (RateProblem(setup.FirstRate?.Month, setup.FirstRate?.Amount) ?? HoursProblem(setup.Hours)) is { } problem)
        {
            return problem;
        }

        if (PayLineProblem(payslip, setup.Line, PayslipKind.Earning, []) is { } lineProblem)
        {
            return new InvalidHourlyPayError(HourlyPayPart.Line, lineProblem);
        }

        payslip.SetHourlyLine(PayLine(payslip, PayslipLineCategory(payslip), setup.Line, PayslipKind.Earning));
        if (before is null)
        {
            payslip.SetHourlyRate(setup.FirstRate!.Month, setup.FirstRate.Amount);
            for (int month = 1; month <= PlanCalculator.MonthsInYear; month++)
            {
                payslip.SetHours(month, setup.Hours!.Value);
            }
        }

        HourlyPay hourly = payslip.Hourly!;
        MoveLines(before, hourly, currentMonth);
        AddDomainEvent(new PayslipHourlyPaySetUpEvent(Id, payslip.Id));

        return hourly;
    }

    /// <summary>
    /// Types the hourly rate of a real payslip for a month, or replaces the one the payslip has for that month. It counts
    /// from its month until a later typed one, and earlier months don't change. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="month">The month: 1 to 12, or <see cref="HourlyRate.DecemberBefore"/>.</param>
    /// <param name="amount">The rate for an hour, above R0.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The rate, or why it was refused: the payslip isn't in the budget or has no hourly rate, or the month or the
    /// amount is wrong.</returns>
    public Result<HourlyRate, BudgetError> TypeHourlyRate(PayslipId payslipId, int month, Money amount, DateOnly currentMonth)
    {
        Result<(Payslip, HourlyPay), BudgetError> found = FindHourlyPay(payslipId);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Payslip payslip, HourlyPay hourly) = found.Value;
        if (RateProblem(month, amount) is { } problem)
        {
            return problem;
        }

        HourlyRate added = payslip.SetHourlyRate(month, amount);
        ReplanAll(hourly.LineIds, currentMonth);
        AddDomainEvent(new PayslipHourlyRateTypedEvent(Id, payslip.Id, month));

        return added;
    }

    /// <summary>
    /// Removes a typed hourly rate, so its months go back to the one before it. The first one can't be removed, since the
    /// pay is worked out from it. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="month">The month it counts from: 1 to 12, or <see cref="HourlyRate.DecemberBefore"/>.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the payslip isn't in the budget or has no hourly rate, it has none typed for
    /// that month, or it is the first one.</returns>
    public UnitResult<BudgetError> RemoveHourlyRate(PayslipId payslipId, int month, DateOnly currentMonth)
    {
        Result<(Payslip, HourlyPay), BudgetError> found = FindHourlyPay(payslipId);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Payslip payslip, HourlyPay hourly) = found.Value;
        if (!hourly.Rates.Any(rate => rate.Month == month))
        {
            return new HourlyRateNotFoundError(payslipId, month);
        }

        if (hourly.FirstMonth == month)
        {
            return new InvalidHourlyPayError(HourlyPayPart.Month, "The first rate can't be removed, because the pay is worked out from it.");
        }

        payslip.RemoveHourlyRate(month);
        ReplanAll(hourly.LineIds, currentMonth);
        AddDomainEvent(new PayslipHourlyRateRemovedEvent(Id, payslip.Id, month));

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Sets the hours that are paid in some months. A frozen month keeps its hours, whatever is given for it, and a month
    /// that isn't given keeps them too. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="hours">The hours by month, from 1 to 12.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The hourly pay, or why it was refused: the payslip isn't in the budget or has no hourly rate, or the hours of
    /// an open month are wrong.</returns>
    public Result<HourlyPay, BudgetError> SetPaidHours(PayslipId payslipId, IReadOnlyDictionary<int, decimal> hours, DateOnly currentMonth)
    {
        Result<(Payslip, HourlyPay), BudgetError> found = FindHourlyPay(payslipId);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Payslip payslip, HourlyPay hourly) = found.Value;
        if (hours.Keys.FirstOrDefault(month => month is < 1 or > PlanCalculator.MonthsInYear, 1) is var wrong and not 1)
        {
            return new InvalidMonthError(wrong);
        }

        int firstOpenMonth = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
        List<KeyValuePair<int, decimal>> open = [.. hours.Where(given => given.Key >= firstOpenMonth)];
        if (open.Select(given => HoursProblem(given.Value)).FirstOrDefault(refused => refused is not null) is { } problem)
        {
            return problem;
        }

        open.ForEach(given => payslip.SetHours(given.Key, given.Value));
        ReplanAll(hourly.LineIds, currentMonth);
        AddDomainEvent(new PayslipHoursChangedEvent(Id, payslip.Id));

        return payslip.Hourly!;
    }

    private Result<(Payslip, HourlyPay), BudgetError> FindHourlyPay(PayslipId payslipId)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        return payslip is null ? new PayslipNotFoundError(payslipId)
            : payslip.Hourly is { } hourly ? (payslip, hourly)
            : new HourlyPayNotFoundError(payslipId);
    }

    private static InvalidHourlyPayError? RateProblem(int? month, Money? amount) =>
        month is not { } given || !HourlyRate.IsValidMonth(given)
            ? new InvalidHourlyPayError(HourlyPayPart.Month, "The month is December of last year or a month of the budget's year.")
        : amount is not { Amount: > 0m }
            ? new InvalidHourlyPayError(HourlyPayPart.Rate, "The rate must be more than R0.")
        : amount.Value.Amount > Money.MaxStoredAmount / PaidHours.Max
            ? new InvalidHourlyPayError(HourlyPayPart.Rate, "The rate is too high to plan a month's pay with.")
        : null;

    private static InvalidHourlyPayError? HoursProblem(decimal? hours) =>
        hours is { } given && PaidHours.IsValid(given)
            ? null
            : new InvalidHourlyPayError(HourlyPayPart.Hours, "The hours of a month are from 0 to 744, with up to two decimals.");
}
