using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.ValueObjects;
using System.Globalization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The packages of the budget's payslips. A payslip with one has its funds and its cash worked out from it.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Works out a payslip's pay from its total package, or changes the cash line and the funds of one that is. Each month
    /// plans the latest typed package at or before it: a fund its percentage of the package or its fixed amount, and the
    /// cash what is left. Months before the first typed package keep what they plan. A line taken into the package loses its
    /// percentage and its typed changes from the current month on, and stops following inflation; amounts for a single month
    /// stay and win. A line taken out keeps what it plans, as typed amounts. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="setup">The cash line, the funds and the first package.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The package, or why it was refused: the payslip isn't in the budget or has an hourly rate, the package or its month is
    /// wrong, a line can't be used, a fund's percentage or amount is wrong, or the funds are more than the package.</returns>
    public Result<PackagePay, BudgetError> SetUpPackage(PayslipId payslipId, PackageSetup setup, DateOnly currentMonth)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return new PayslipNotFoundError(payslipId);
        }

        if (payslip.Hourly is not null)
        {
            return new PayAlreadyWorkedOutError(payslipId, "The payslip's pay is worked out from its hourly rate. Stop working it out before you set up a package.");
        }

        PackagePay? before = payslip.Package;
        if (before is null && TypedPackageProblem(setup.FirstPackage?.Month, setup.FirstPackage?.Amount) is { } packageProblem)
        {
            return packageProblem;
        }

        if (PackageLinesProblem(payslip, setup) is { } linesProblem)
        {
            return linesProblem;
        }

        // The new lines have no ID yet, so a stand-in counts for each until they are made
        List<(LineId LineId, FundShare Share)> planned =
        [
            .. setup.Funds.Select(fund => (fund.Line is ExistingPayLine existing ? existing.LineId : LineId.NewId(), fund.Share))
        ];
        PackagePay asPlanned = new(
            LineId.NewId(),
            planned.Select((fund, position) => new Fund(fund.LineId, fund.Share, position)),
            before?.TypedPackages ?? [setup.FirstPackage!]);
        if (FundsProblem(asPlanned, OverridesOf, BudgetCalendar.FirstOpenMonth(Year, currentMonth)) is { } fundsProblem)
        {
            return fundsProblem;
        }

        CategoryId categoryId = PayslipLineCategory(payslip);
        LineId cashLineId = PayLine(payslip, categoryId, setup.Cash, PayslipKind.Earning);
        List<(LineId LineId, FundShare Share)> funds =
        [
            .. setup.Funds.Select(fund => (PayLine(payslip, categoryId, fund.Line, PayslipKind.CompanyContribution), fund.Share))
        ];
        if (before is null)
        {
            payslip.SetTypedPackage(setup.FirstPackage!.Month, setup.FirstPackage.Amount);
        }

        payslip.SetPackageLines(cashLineId, funds);
        PackagePay package = payslip.Package!;
        MoveLines(before, package, currentMonth);
        AddDomainEvent(new PayslipPackageSetUpEvent(Id, payslip.Id));

        return package;
    }

    /// <summary>
    /// Types the package of a real payslip for a month, or replaces the one the payslip has for that month. It counts from
    /// its month until a later typed one, and earlier months don't change. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="month">The month: 1 to 12, or <see cref="TypedPackage.DecemberBefore"/>.</param>
    /// <param name="amount">The package, above R0.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The typed package, or why it was refused: the payslip isn't in the budget or has no package, the month or the
    /// amount is wrong, or the funds are more than the package.</returns>
    public Result<TypedPackage, BudgetError> TypePackage(PayslipId payslipId, int month, Money amount, DateOnly currentMonth)
    {
        Result<(Payslip, PackagePay), BudgetError> found = FindPackage(payslipId);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Payslip payslip, PackagePay package) = found.Value;
        if (TypedPackageProblem(month, amount) is { } problem)
        {
            return problem;
        }

        PackagePay asTyped = new(
            package.CashLineId,
            package.Funds,
            [.. package.TypedPackages.Where(typed => typed.Month != month), new TypedPackage(month, amount)]);
        if (FundsProblem(asTyped, OverridesOf, BudgetCalendar.FirstOpenMonth(Year, currentMonth)) is { } fundsProblem)
        {
            return fundsProblem;
        }

        TypedPackage added = payslip.SetTypedPackage(month, amount);
        ReplanAll(package.LineIds, currentMonth);
        AddDomainEvent(new PayslipPackageTypedEvent(Id, payslip.Id, month));

        return added;
    }

    /// <summary>
    /// Removes a typed package, so its months go back to the one before it. The first one can't be removed, since the pay is
    /// worked out from it. Nothing changes when it is refused.
    /// </summary>
    /// <param name="payslipId">The payslip.</param>
    /// <param name="month">The month it counts from: 1 to 12, or <see cref="TypedPackage.DecemberBefore"/>.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Success, or why it was refused: the payslip isn't in the budget or has no package, it has none typed for that
    /// month, it is the first one, or the funds are more than the package before it.</returns>
    public UnitResult<BudgetError> RemoveTypedPackage(PayslipId payslipId, int month, DateOnly currentMonth)
    {
        Result<(Payslip, PackagePay), BudgetError> found = FindPackage(payslipId);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Payslip payslip, PackagePay package) = found.Value;
        if (!package.TypedPackages.Any(typed => typed.Month == month))
        {
            return new TypedPackageNotFoundError(payslipId, month);
        }

        if (package.TypedPackages[0].Month == month)
        {
            return new InvalidPackageError(PackagePart.Month, "The first package can't be removed, because the pay is worked out from it.");
        }

        PackagePay without = new(package.CashLineId, package.Funds, package.TypedPackages.Where(typed => typed.Month != month));
        if (FundsProblem(without, OverridesOf, BudgetCalendar.FirstOpenMonth(Year, currentMonth)) is { } fundsProblem)
        {
            return fundsProblem;
        }

        payslip.RemoveTypedPackage(month);
        ReplanAll(package.LineIds, currentMonth);
        AddDomainEvent(new PayslipTypedPackageRemovedEvent(Id, payslip.Id, month));

        return UnitResult.Success<BudgetError>();
    }

    private Result<(Payslip, PackagePay), BudgetError> FindPackage(PayslipId payslipId)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        return payslip is null ? new PayslipNotFoundError(payslipId)
            : payslip.Package is { } package ? (payslip, package)
            : new PackageNotFoundError(payslipId);
    }

    private IReadOnlyCollection<Override> OverridesOf(LineId lineId) => _lines.Find(l => l.Id == lineId)?.Overrides ?? [];

    private static InvalidPackageError? TypedPackageProblem(int? month, Money? amount) =>
        month is not { } given || !TypedPackage.IsValidMonth(given)
            ? new InvalidPackageError(PackagePart.Month, "The month is December of last year or a month of the budget's year.")
        : amount is not { Amount: > 0m }
            ? new InvalidPackageError(PackagePart.Amount, "The package must be more than R0.")
        : !amount.Value.IsWithinStoredRange
            ? new InvalidPackageError(PackagePart.Amount, "An amount can be no more than R9 999 999 999 999 999.99.")
        : null;

    // Why the lines or what the funds take can't be used; nothing when they can
    private InvalidPackageError? PackageLinesProblem(Payslip payslip, PackageSetup setup)
    {
        HashSet<LineId> used = [];
        if (PayLineProblem(payslip, setup.Cash, PayslipKind.Earning, used) is { } cash)
        {
            return new InvalidPackageError(PackagePart.Cash, cash);
        }

        foreach (FundSetup fund in setup.Funds)
        {
            string? problem = PayLineProblem(payslip, fund.Line, PayslipKind.CompanyContribution, used) ?? fund.Share switch
            {
                PercentOfPackage percent when !Percentage.IsValidRate(percent.Percent) =>
                    "A fund's percentage is from 0 to 100 with up to four decimals.",
                FixedFundAmount amount when amount.Amount.Amount < 0m || !amount.Amount.IsWithinStoredRange =>
                    "A fund's amount can't be below zero, and can be no more than R9 999 999 999 999 999.99.",
                PercentOfPackage or FixedFundAmount => null
            };
            if (problem is not null)
            {
                return new InvalidPackageError(PackagePart.Funds, problem);
            }
        }

        return null;
    }

    // The funds of the package a line is a fund of, checked as if the lines had the overrides given
    private InvalidPackageError? FundsProblem(Line line, Func<LineId, IReadOnlyCollection<Override>> overridesOf, DateOnly currentMonth) =>
        PayUsing(line.Id) is PackagePay package && package.CashLineId != line.Id
            ? FundsProblem(package, overridesOf, BudgetCalendar.FirstOpenMonth(Year, currentMonth))
            : null;

    // Why the funds don't fit in the package in an open month, or in next year's, which starts with December's package and
    // no month typed over; nothing when they do
    private static InvalidPackageError? FundsProblem(PackagePay package, Func<LineId, IReadOnlyCollection<Override>> overridesOf, int firstOpenMonth)
    {
        for (int month = firstOpenMonth; month <= PlanCalculator.MonthsInYear; month++)
        {
            if (package.For(month) is { } typed
                && package.Funds.Sum(fund => (overridesOf(fund.LineId).FirstOrDefault(o => o.Month == month)?.Amount
                    ?? PayslipCalculator.Fund(typed.Amount, fund.Share)).Amount) > typed.Amount.Amount)
            {
                return TooMuch(month);
            }
        }

        Money last = package.TypedPackages[^1].Amount;
        return package.Funds.Sum(fund => PayslipCalculator.Fund(last, fund.Share).Amount) > last.Amount
            ? TooMuch(PlanCalculator.MonthsInYear)
            : null;

        static InvalidPackageError TooMuch(int month) => new(
            PackagePart.Funds,
            $"The funds are more than the package in {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month)}, so no cash is left.");
    }
}
