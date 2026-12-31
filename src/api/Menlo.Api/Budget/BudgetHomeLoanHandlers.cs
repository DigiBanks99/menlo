using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// Reads, sets up and removes a budget's home loan. The interest rates come from the global variables and are copied into
/// the loan. When next year's budget has a copy of the loan, setting this one up starts that copy again.
/// </summary>
public sealed class BudgetHomeLoanHandlers(
    IBudgetContext context,
    BudgetLineHandlers lineHandlers,
    MemberHandlers memberHandlers,
    RentalUnitHandlers rentalUnitHandlers,
    IGlobalVariables variables,
    HomeLoanPlanner planner,
    TimeProvider time)
{
    /// <summary>
    /// Reads a year's home loan, or what is needed to set one up.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The loan or the setup, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<HomeLoanPageDto?> GetAsync(int year, CancellationToken cancellationToken)
    {
        if (await context.LoadBudgetAsync(year, cancellationToken) is not { } budget)
        {
            return null;
        }

        return budget.HomeLoan is { } loan
            ? new HomeLoanPageDto(year, ToDto(budget, loan, await variables.InterestRatesAsync(cancellationToken)), null)
            : new HomeLoanPageDto(year, null, await SetupAsync(budget, cancellationToken));
    }

    /// <summary>
    /// Sets up a year's home loan with its lines and the rental unit's share, saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">What to set up.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or what
    /// <see cref="BudgetAggregate.SetUpHomeLoan"/> refuses. Nothing changes then.</returns>
    public async Task<UnitResult<BudgetError>> SetUpAsync(int year, SetUpHomeLoanRequest request, CancellationToken cancellationToken)
    {
        if (await context.LoadBudgetAsync(year, cancellationToken) is not { } budget)
        {
            return new BudgetNotFoundError(year);
        }

        HomeLoanLineChoice? Choice(HomeLoanLineKind kind) => request.Lines.GetValueOrDefault(kind) switch
        {
            null => null,
            { LineId: { } lineId } => new ExistingHomeLoanLine(new LineId(lineId)),
            { Amount: var amount } => new NewHomeLoanLine(amount is { } rand ? Money.Create(rand, PlanCalculator.Currency).Value : null)
        };

        List<Payer> payers = BudgetLineHandlers.ToPayers(request.Payers);
        IReadOnlyList<Dated<InterestRate>> rates = await variables.InterestRatesAsync(cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        HomeLoanSetup setup = new(
            Money.Create(request.Owed, PlanCalculator.Currency).Value,
            request.OwedAtEndOf,
            request.MonthsLeft,
            rates,
            Choice(HomeLoanLineKind.Interest) ?? new NewHomeLoanLine(),
            Choice(HomeLoanLineKind.Capital) ?? new NewHomeLoanLine(),
            Choice(HomeLoanLineKind.ExtraPayments),
            Choice(HomeLoanLineKind.HomeownersInsurance),
            Choice(HomeLoanLineKind.BondInsurance),
            Choice(HomeLoanLineKind.MonthlyFee),
            payers,
            request.CategoryName,
            request.RentalUnitId is { } unit ? new HomeLoanRentalShare(new RentalUnitId(unit), request.RentalPercent) : null);

        Result<HomeLoan, BudgetError> set = budget.SetUpHomeLoan(
            setup,
            await lineHandlers.SignedInAsync(payers, null, cancellationToken),
            currentMonth,
            await lineHandlers.ExistingUnitsAsync(request.RentalUnitId, cancellationToken));
        if (set.IsFailure)
        {
            return set.Error;
        }

        await planner.AfterSetUpAsync(budget, cancellationToken);
        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken, rates);
        await context.SaveChangesAsync(cancellationToken);

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Removes a year's home loan and keeps its lines, with what they plan.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or the budget no home loan.</returns>
    public async Task<UnitResult<BudgetError>> RemoveAsync(int year, CancellationToken cancellationToken)
    {
        if (await context.LoadBudgetAsync(year, cancellationToken) is not { } budget)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> removed = budget.RemoveHomeLoan(BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsSuccess)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return removed;
    }

    /// <summary>
    /// Adds a withdrawal to a year's home loan, and plans it again.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="date">The day it was drawn.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or what
    /// <see cref="BudgetAggregate.AddHomeLoanWithdrawal"/> refuses.</returns>
    public Task<UnitResult<BudgetError>> AddWithdrawalAsync(int year, DateOnly date, Money amount, CancellationToken cancellationToken) =>
        ChangeAsync(year, budget => planner.WithdrawAsync(budget, date, amount, cancellationToken), cancellationToken);

    /// <summary>
    /// Removes a withdrawal from a year's home loan, and plans it again.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="withdrawalId">The withdrawal.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or why it is refused: the year has no budget, the budget no home loan, or the loan no such
    /// withdrawal.</returns>
    public Task<UnitResult<BudgetError>> RemoveWithdrawalAsync(int year, Guid withdrawalId, CancellationToken cancellationToken) =>
        ChangeAsync(
            year,
            budget => planner.RemoveWithdrawalAsync(budget, new HomeLoanWithdrawalId(withdrawalId), cancellationToken),
            cancellationToken);

    private async Task<UnitResult<BudgetError>> ChangeAsync(
        int year,
        Func<BudgetAggregate, Task<UnitResult<BudgetError>>> change,
        CancellationToken cancellationToken)
    {
        if (await context.LoadBudgetAsync(year, cancellationToken) is not { } budget)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> changed = await change(budget);
        if (changed.IsSuccess)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return changed;
    }

    private HomeLoanDto ToDto(BudgetAggregate budget, HomeLoan loan, IReadOnlyList<Dated<InterestRate>> interestRates)
    {
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        IReadOnlyList<HomeLoanMonth> months = budget.HomeLoanMonths(currentMonth);
        HomeLoanMonth? over = months.LastOrDefault(month => month.Month < currentMonth);
        HomeLoanMonth? next = months.FirstOrDefault(month => month.Month >= currentMonth);
        DateOnly owedAtEndOf = over?.Month ?? loan.OwedAtEndOf;

        // Amounts typed over can clear the loan before its term ends
        DateOnly lastMonth = months.FirstOrDefault(month => month.OwedAtEnd.Amount == 0m)?.Month ?? loan.OwedAtEndOf.AddMonths(loan.MonthsLeft);
        DateOnly rateOn = RateDate(budget, loan);
        HomeLoanRate rate = loan.Rates.Last(r => r.CountsFrom <= rateOn);
        Result<(DateOnly First, DateOnly Last), BudgetError> days = budget.HomeLoanWithdrawalDays(BudgetCalendar.Today(time.GetUtcNow()));

        return new HomeLoanDto(
            (over?.OwedAtEnd ?? loan.Owed).Amount,
            owedAtEndOf,
            rate.Percent,
            rate.CountsFrom,
            interestRates.Any(r => r.CountsFrom <= rateOn),
            next?.Repayment.Amount,
            next?.Month,
            Math.Max(0, MonthsBetween(owedAtEndOf, lastMonth)),
            lastMonth,
            [
                .. budget.Lines
                    .Select(line => (Line: line, Kind: loan.KindOf(line.Id)))
                    .Where(used => used.Kind is not null)
                    .OrderBy(used => used.Kind)
                    .Select(used => new HomeLoanLineDto(used.Kind!.Value, used.Line.Id.Value, used.Line.Name))
            ],
            [.. months.Select(month => new HomeLoanMonthDto(month.Month, month.Interest.Amount, month.Capital.Amount, month.OwedAtEnd.Amount))],
            [.. loan.Payments.Extra.Where(payment => payment.On >= loan.FirstMonth).Select(payment => new HomeLoanExtraPaymentDto(payment.On, payment.Amount.Amount))],
            CategoriesOf(budget, loan.ExtraPaymentsLineId),
            [.. loan.Withdrawals.Select(withdrawal => new HomeLoanWithdrawalDto(withdrawal.Id.Value, withdrawal.Date, withdrawal.Amount.Amount))],
            days.IsSuccess ? new HomeLoanDaysDto(days.Value.First, days.Value.Last) : null);
    }

    private static IReadOnlyList<Guid> CategoriesOf(BudgetAggregate budget, LineId? lineId)
    {
        if (budget.Lines.FirstOrDefault(line => line.Id == lineId) is not { } line)
        {
            return [];
        }

        CategoryId? parent = budget.Categories.First(category => category.Id == line.CategoryId).ParentId;

        return parent is { } top ? [top.Value, line.CategoryId.Value] : [line.CategoryId.Value];
    }

    // The date the page reads the rate on: today, within the time the loan covers in this year
    private DateOnly RateDate(BudgetAggregate budget, HomeLoan loan)
    {
        DateOnly today = BudgetCalendar.Today(time.GetUtcNow());
        DateOnly end = new(budget.Year, 12, 31);
        DateOnly on = today > end ? end : today;

        return on < loan.FirstMonth ? loan.FirstMonth : on;
    }

    private static int MonthsBetween(DateOnly from, DateOnly to) =>
        ((to.Year - from.Year) * PlanCalculator.MonthsInYear) + to.Month - from.Month;

    private async Task<HomeLoanSetupDto> SetupAsync(BudgetAggregate budget, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<DateOnly>, BudgetError> months = budget.HomeLoanStartMonths(BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        Dictionary<CategoryId, string> categories = budget.Categories.ToDictionary(category => category.Id, category => category.Name);

        return new HomeLoanSetupDto(
            months.IsSuccess ? months.Value : [],
            months.IsSuccess ? null : months.Error.Message,
            [.. (await variables.InterestRatesAsync(cancellationToken)).Select(rate => new HomeLoanRateDto(rate.Value.Percent, rate.CountsFrom))],
            [
                .. budget.Lines
                    .Where(BudgetAggregate.CanBeUsedForHomeLoan)
                    .Select(line => new HomeLoanLineOptionDto(line.Id.Value, $"{categories[line.CategoryId]} > {line.Name}"))
                    .OrderBy(line => line.Name, StringComparer.OrdinalIgnoreCase)
            ],
            await memberHandlers.ListAsync(cancellationToken),
            await rentalUnitHandlers.ListAsync(cancellationToken));
    }
}
