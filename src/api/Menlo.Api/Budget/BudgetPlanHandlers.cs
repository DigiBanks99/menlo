using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with a budget's plan: commit monthly amounts to its lines, and read what each line plans. The JSON
/// endpoints call these, and so will the budget page.
/// </summary>
public sealed class BudgetPlanHandlers(IBudgetContext context, IUserContext users, TimeProvider time)
{
    /// <summary>
    /// Commits amounts to lines from a month onwards. The dated changes and the recalculated planned amounts are saved
    /// together, in one transaction, so they can't drift apart.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The month and the amounts.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="markSetUp">Whether the committed lines' categories are marked set up. An import passes false.</param>
    /// <param name="expectedVersion">The budget's version the caller read, or <see langword="null"/> to commit whatever
    /// the budget is. When given, it is compared with the version the budget was loaded at, and the save only writes
    /// the budget at that version, so a change in between is refused too.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>The months recalculated for each line, or why the commit is refused: the year has no budget, the budget
    /// is no longer at the expected version, the month isn't a month or is before the current month, an amount is below
    /// zero, a line is in it twice, or the budget has no such line.</returns>
    public async Task<Result<CommitDto, BudgetError>> CommitAsync(
        int year,
        CommitRequest request,
        CancellationToken cancellationToken,
        bool markSetUp = true,
        string? expectedVersion = null,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        if (expectedVersion is not null && !IsVersion(budget, expectedVersion))
        {
            return new BudgetChangedError();
        }

        List<LineAmount> amounts = [];
        foreach (LineAmountDto change in request.Changes ?? [])
        {
            Result<Money, Error> amount = Money.CreateStorable(change.Amount, PlanCalculator.Currency);
            if (amount.IsFailure)
            {
                return new InvalidCommitError(amount.Error.Message);
            }

            amounts.Add(new LineAmount(new LineId(change.LineId), amount.Value));
        }

        Result<IReadOnlyList<CommittedLine>, BudgetError> committed = budget.Commit(
            request.FromMonth,
            amounts,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            markSetUp);
        if (committed.IsFailure)
        {
            return committed.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (Exception exception) when (expectedVersion is not null && BudgetConflicts.IsConflict(exception))
            {
                // The loaded version is the one the save writes against, so a change since the load fails the save
                return new BudgetChangedError();
            }
        }

        return new CommitDto(
            request.FromMonth,
            [
                .. committed.Value.Select(line => new CommittedLineDto(
                    line.LineId.Value,
                    [.. line.Months.Select(planned => new PlannedMonthDto(planned.Month, planned.Amount.Amount))]))
            ]);
    }

    /// <summary>
    /// Overrides one month of a line. The override and the line's recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="request">The amount the month plans instead.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The overridden month, or why it is refused: the year has no budget or no such line, the month isn't a
    /// month or is before the current month, or the amount is below zero.</returns>
    public async Task<Result<OverrideDto, BudgetError>> OverrideAsync(
        int year,
        Guid lineId,
        int month,
        OverrideRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Result<PlannedAmount, BudgetError> overridden = budget.Override(
            new LineId(lineId),
            month,
            Money.Create(request.Amount, PlanCalculator.Currency).Value,
            currentMonth);
        if (overridden.IsFailure)
        {
            return overridden.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        PlannedAmount planned = overridden.Value;
        return new OverrideDto(lineId, planned.Month, planned.Amount.Amount, planned.CalculatedAmount.Amount);
    }

    /// <summary>
    /// Removes the override on one month of a line, so the month plans its calculated amount again. The removal and the
    /// line's recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Success, or why it is refused: the year has no budget or no such line, the month isn't a month or is
    /// before the current month, or the month has no override.</returns>
    public async Task<UnitResult<BudgetError>> RemoveOverrideAsync(
        int year,
        Guid lineId,
        int month,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Result<PlannedAmount, BudgetError> removed = budget.RemoveOverride(new LineId(lineId), month, currentMonth);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Adds a yearly change to a line. The change and the line's recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The month it starts in, and its percentage or amount.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The yearly change and what the line now plans, or why it is refused: the year has no budget or no such
    /// line, the month isn't a month or is before the current month, or it isn't exactly one of a valid percentage
    /// or an amount.</returns>
    public async Task<Result<YearlyChangeDto, BudgetError>> AddYearlyChangeAsync(
        int year,
        Guid lineId,
        YearlyChangeRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Money? amount = request.Amount is { } rand ? Money.Create(rand, PlanCalculator.Currency).Value : null;
        Result<YearlyChange, BudgetError> added = budget.AddYearlyChange(
            new LineId(lineId),
            request.FromMonth,
            request.Percent,
            amount,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (added.IsFailure)
        {
            return added.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        Line line = budget.Lines.Single(l => l.Id.Value == lineId);
        return ToDto(added.Value, line, BudgetCalendar.CurrentMonth(time.GetUtcNow()), year);
    }

    /// <summary>
    /// Chooses whether a line follows inflation: year copy then raises it in January. No amount of this year changes.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="follows">Whether it follows inflation.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Success, or why it is refused: the year has no budget or no such line, or Menlo works the line's amount
    /// out.</returns>
    public async Task<UnitResult<BudgetError>> FollowInflationAsync(int year, Guid lineId, bool follows, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Line, BudgetError> changed = budget.FollowInflation(new LineId(lineId), follows);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await context.SaveChangesAsync(cancellationToken);

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Changes who pays for a line from a month onwards. Planned amounts don't change, so only the split is saved.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The month the split starts in, and the payers.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The split, or why it is refused: the year has no budget or no such line, the month isn't a month or is
    /// before the current month, the payers are wrong, or a payer hasn't signed in.</returns>
    public async Task<Result<PayersChangeDto, BudgetError>> ChangePayersAsync(
        int year,
        Guid lineId,
        PayersChangeRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        List<Payer> payers = BudgetLineHandlers.ToPayers(request.Payers);
        List<UserId> named = [.. payers.Select(payer => payer.UserId)];
        HashSet<UserId> members = (await users.Users
                .AsNoTracking()
                .Where(user => named.Contains(user.Id))
                .Select(user => user.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        Result<IReadOnlyList<Payer>, BudgetError> changed = budget.SetPayers(
            new LineId(lineId),
            request.FromMonth,
            payers,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            members);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return new PayersChangeDto(
            lineId,
            request.FromMonth,
            [.. changed.Value.Select(payer => new PayerDto(payer.UserId.Value, payer.Percent))]);
    }

    /// <summary>
    /// Adds a triggered who-pays change to a line: a whole split that starts in the trigger's month and moves with it.
    /// Planned amounts don't change, so only the split is saved.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The trigger and the payers.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The change, or why it is refused: the year has no budget, no such line or trigger, the payers are wrong,
    /// or a payer hasn't signed in.</returns>
    public async Task<Result<TriggeredPayersDto, BudgetError>> AddTriggeredPayersAsync(
        int year,
        Guid lineId,
        TriggeredPayersRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        List<Payer> payers = BudgetLineHandlers.ToPayers(request.Payers);
        List<UserId> named = [.. payers.Select(payer => payer.UserId)];
        HashSet<UserId> members = (await users.Users
                .AsNoTracking()
                .Where(user => named.Contains(user.Id))
                .Select(user => user.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        Result<TriggeredPayerChange, BudgetError> added = budget.AddTriggeredPayers(
            new LineId(lineId),
            new TriggerId(request.TriggerId),
            payers,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            members);
        if (added.IsFailure)
        {
            return added.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(added.Value, new LineId(lineId));
    }

    /// <summary>
    /// Removes a triggered who-pays change from a line. Months before the current month keep who paid.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="effectId">The change's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or the budget has no such line or the line no
    /// such change.</returns>
    public async Task<UnitResult<BudgetError>> RemoveTriggeredPayersAsync(
        int year,
        Guid lineId,
        Guid effectId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> removed = budget.RemoveTriggeredPayers(
            new LineId(lineId),
            new TriggeredPayerChangeId(effectId),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Adds a triggered rental share to an expense line: a rental unit's percentage of the line from the trigger's
    /// month, moving with it. A rental share changes no planned amount, so only the share is saved.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The trigger, the rental unit and the percentage.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The share, or why it is refused: the year has no budget, no such line or trigger, the percentage isn't
    /// from 0 to 100 or would give the line's rental units more than all of it, the line is income, or the rental unit
    /// doesn't exist.</returns>
    public async Task<Result<TriggeredRentalShareDto, BudgetError>> AddTriggeredRentalShareAsync(
        int year,
        Guid lineId,
        TriggeredRentalShareRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        RentalUnitId unitId = new(request.RentalUnitId);
        HashSet<RentalUnitId> existing = await context.RentalUnits.AsNoTracking().AnyAsync(unit => unit.Id == unitId, cancellationToken)
            ? [unitId]
            : [];

        Result<TriggeredRentalShare, BudgetError> added = budget.AddTriggeredRentalShare(
            new LineId(lineId),
            new TriggerId(request.TriggerId),
            unitId,
            request.Percent,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            existing);
        if (added.IsFailure)
        {
            return added.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(added.Value, new LineId(lineId));
    }

    /// <summary>
    /// Removes a triggered rental share from a line. Months before the current month keep each unit's share.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="effectId">The share's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or the budget has no such line or the line no
    /// such share.</returns>
    public async Task<UnitResult<BudgetError>> RemoveTriggeredRentalShareAsync(
        int year,
        Guid lineId,
        Guid effectId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> removed = budget.RemoveTriggeredRentalShare(
            new LineId(lineId),
            new TriggeredRentalShareId(effectId),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Sets a rental unit's share of an expense line from a month onwards. A rental share changes no planned amount, so
    /// only the share is saved.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The rental unit, the percentage, and the month it starts in.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The share, or why it is refused: the year has no budget or no such line, the month isn't a month or is
    /// before the current month, the percentage isn't from 0 to 100 or would give the line's rental units more than all
    /// of it, the line is income, or the rental unit doesn't exist.</returns>
    public async Task<Result<RentalShareDto, BudgetError>> SetRentalShareAsync(
        int year,
        Guid lineId,
        RentalShareRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        RentalUnitId unitId = new(request.RentalUnitId);
        HashSet<RentalUnitId> existing = await context.RentalUnits.AsNoTracking().AnyAsync(unit => unit.Id == unitId, cancellationToken)
            ? [unitId]
            : [];

        Result<RentalShare, BudgetError> set = budget.SetRentalShare(
            new LineId(lineId),
            unitId,
            request.FromMonth,
            request.Percent,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            existing);
        if (set.IsFailure)
        {
            return set.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return new RentalShareDto(lineId, set.Value.RentalUnitId.Value, set.Value.FromMonth, set.Value.Percent);
    }

    /// <summary>
    /// Removes a yearly change from a line, recalculating the line from the current month only. The removal and the
    /// recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="yearlyChangeId">The yearly change's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or the budget has no such line or the line no
    /// such yearly change.</returns>
    public async Task<UnitResult<BudgetError>> RemoveYearlyChangeAsync(
        int year,
        Guid lineId,
        Guid yearlyChangeId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> removed = budget.RemoveYearlyChange(
            new LineId(lineId),
            new YearlyChangeId(yearlyChangeId),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Gives an event line an amount in one month. The amount and the line's recalculated planned amounts are saved
    /// together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="request">The amount the month plans.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The month's amount, or why it is refused: the year has no budget or no such line, the line isn't an
    /// event line, the month isn't a month or is before the current month, or the amount is below zero.</returns>
    public async Task<Result<EventAmountDto, BudgetError>> SetEventAmountAsync(
        int year,
        Guid lineId,
        int month,
        EventAmountRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<PlannedAmount, BudgetError> set = budget.SetEventAmount(
            new LineId(lineId),
            month,
            Money.Create(request.Amount, PlanCalculator.Currency).Value,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (set.IsFailure)
        {
            return set.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return new EventAmountDto(lineId, set.Value.Month, set.Value.Amount.Amount);
    }

    /// <summary>
    /// Removes an event line's amount in one month, so the month plans R0 again. The removal and the line's
    /// recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Success, or why it is refused: the year has no budget or no such line, the line isn't an event line,
    /// the month isn't a month or is before the current month, or the month has no amount.</returns>
    public async Task<UnitResult<BudgetError>> RemoveEventAmountAsync(
        int year,
        Guid lineId,
        int month,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<PlannedAmount, BudgetError> removed = budget.RemoveEventAmount(
            new LineId(lineId),
            month,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Adds a conditional change to a line, recalculating the line from the current month. The change and the
    /// recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The trigger, and the percentage or amount.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The conditional change with the months it now plans, or why it is refused: the year has no budget, or
    /// no such line or trigger, or the change isn't exactly one of a percentage or an amount.</returns>
    public async Task<Result<ConditionalChangeDto, BudgetError>> AddConditionalChangeAsync(
        int year,
        Guid lineId,
        ConditionalChangeRequest request,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Money? amount = request.Amount is { } rand ? Money.Create(rand, PlanCalculator.Currency).Value : null;
        Result<ConditionalChange, BudgetError> added = budget.AddConditionalChange(
            new LineId(lineId),
            new TriggerId(request.TriggerId),
            request.Percent,
            amount,
            currentMonth);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        Line line = budget.Lines.Single(l => l.Id.Value == lineId);
        return ToDto(
            added.Value,
            line.Id,
            [
                .. line.PlannedAmounts
                    .Where(p => BudgetCalendar.StateOf(year, p.Month, currentMonth) != BudgetMonthState.Frozen)
                    .OrderBy(p => p.Month)
                    .Select(p => new PlannedMonthDto(p.Month, p.Amount.Amount))
            ]);
    }

    /// <summary>
    /// Adds one conditional change of a list to a line, without saving: the caller saves once for the whole list. A change
    /// that is the same as one already on its line (the same trigger and the same rate) is skipped, not added again. An
    /// event line plans its own amounts in chosen months, so a trigger would change nothing there and the change is
    /// refused.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The trigger, and the percentage or amount.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The conditional change with what its line now plans from the current month, and whether it was added, or
    /// why it is refused: the year has no budget, or no such line or trigger, the line is an event line, or the change
    /// isn't exactly one of a percentage or an amount.</returns>
    public async Task<Result<ConditionalChangeBatchResult, BudgetError>> AddConditionalChangeToBatchAsync(
        int year,
        Guid lineId,
        ConditionalChangeRequest request,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Line? existing = budget.Lines.FirstOrDefault(l => l.Id.Value == lineId);
        if (existing?.LineType == LineType.Event)
        {
            return new TriggeredChangeOnEventLineError(existing.Id);
        }

        ConditionalChange? identical = existing?.ConditionalChanges.FirstOrDefault(c =>
            c.TriggerId.Value == request.TriggerId && c.Percent == request.Percent && c.Amount?.Amount == request.Amount);
        if (existing is not null && identical is not null)
        {
            return new ConditionalChangeBatchResult(ToDto(identical, existing.Id, PlannedFromNow(year, existing, currentMonth)), false);
        }

        Money? amount = request.Amount is { } rand ? Money.Create(rand, PlanCalculator.Currency).Value : null;
        Result<ConditionalChange, BudgetError> added = budget.AddConditionalChange(
            new LineId(lineId),
            new TriggerId(request.TriggerId),
            request.Percent,
            amount,
            currentMonth);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        Line line = budget.Lines.Single(l => l.Id.Value == lineId);
        return new ConditionalChangeBatchResult(ToDto(added.Value, line.Id, PlannedFromNow(year, line, currentMonth)), true);
    }

    /// <summary>
    /// What a line plans for each month from the current month to December, as the loaded budget has it. A tool that
    /// changes a list without saving reads it after each change.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The months, or none when the year has no budget or the budget has no such line.</returns>
    public async Task<IReadOnlyList<PlannedMonthDto>> PlannedFromNowAsync(int year, Guid lineId, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        Line? line = budget?.Lines.FirstOrDefault(l => l.Id.Value == lineId);
        return line is null ? [] : PlannedFromNow(year, line, BudgetCalendar.CurrentMonth(time.GetUtcNow()));
    }

    /// <summary>
    /// Finds the line a seasonal variation, conditional change or yearly change is on.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="kind">Which kind of change the ID is of.</param>
    /// <param name="id">The change's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The line's ID, or <see langword="null"/> when the year has no budget or none of its lines has such a
    /// change.</returns>
    public async Task<Guid?> FindLineOfAsync(int year, AdjustmentKind kind, Guid id, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        return budget?.Lines.FirstOrDefault(l => kind switch
        {
            AdjustmentKind.SeasonalVariation => l.SeasonalVariations.Any(v => v.Id.Value == id),
            AdjustmentKind.ConditionalChange => l.ConditionalChanges.Any(c => c.Id.Value == id),
            _ => l.YearlyChanges.Any(y => y.Id.Value == id),
        })?.Id.Value;
    }

    /// <summary>
    /// Finds the line that holds a trigger effect: a triggered who-pays change or a triggered rental share.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="rentalShare"><see langword="true"/> to look for a triggered rental share, <see langword="false"/> for a triggered who-pays change.</param>
    /// <param name="effectId">The effect's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The line's ID, or <see langword="null"/> when the year has no budget or none of its lines has such an effect.</returns>
    public async Task<Guid?> FindLineOfTriggerEffectAsync(int year, bool rentalShare, Guid effectId, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        return budget?.Lines.FirstOrDefault(l => rentalShare
            ? l.TriggeredRentalShares.Any(s => s.Id.Value == effectId)
            : l.TriggeredPayerChanges.Any(c => c.Id.Value == effectId))?.Id.Value;
    }

    private static IReadOnlyList<PlannedMonthDto> PlannedFromNow(int year, Line line, DateOnly currentMonth) =>
    [
        .. line.PlannedAmounts
            .Where(p => BudgetCalendar.StateOf(year, p.Month, currentMonth) != BudgetMonthState.Frozen)
            .OrderBy(p => p.Month)
            .Select(p => new PlannedMonthDto(p.Month, p.Amount.Amount))
    ];

    /// <summary>
    /// Removes a conditional change from a line, recalculating the line from the current month only. The removal and
    /// the recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="conditionalChangeId">The conditional change's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or the budget has no such line or the line no
    /// such conditional change.</returns>
    public async Task<UnitResult<BudgetError>> RemoveConditionalChangeAsync(
        int year,
        Guid lineId,
        Guid conditionalChangeId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> removed = budget.RemoveConditionalChange(
            new LineId(lineId),
            new ConditionalChangeId(conditionalChangeId),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Adds a seasonal variation to a line. The variation and the line's recalculated planned amounts are saved
    /// together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="request">The months it shapes, and its percentage or amount.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The variation and what the line now plans, or why it is refused: the year has no budget or no such
    /// line, a month isn't a month, no month is open, the months are none or repeat, it isn't exactly one of a valid
    /// percentage or an amount, or the line is an event line.</returns>
    public async Task<Result<SeasonalVariationDto, BudgetError>> AddSeasonalVariationAsync(
        int year,
        Guid lineId,
        SeasonalVariationRequest request,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Money? amount = request.Amount is { } rand ? Money.Create(rand, PlanCalculator.Currency).Value : null;
        Result<SeasonalVariation, BudgetError> added = budget.AddSeasonalVariation(
            new LineId(lineId),
            request.Months ?? [],
            request.Percent,
            amount,
            currentMonth);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        Line line = budget.Lines.Single(l => l.Id.Value == lineId);
        return ToDto(
            added.Value,
            line.Id,
            [
                .. line.PlannedAmounts
                    .Where(p => BudgetCalendar.StateOf(year, p.Month, currentMonth) != BudgetMonthState.Frozen)
                    .OrderBy(p => p.Month)
                    .Select(p => new PlannedMonthDto(p.Month, p.Amount.Amount))
            ]);
    }

    /// <summary>
    /// Adds one seasonal variation of a list to a line, without saving: the caller saves once for the whole list. An item
    /// that is the same as one already on its line (the same months and the same rate) is skipped, not added again.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="item">The variation to add, and the line to add it to.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The variation with what its line now plans from the current month, and whether it was added, or why it
    /// is refused: the year has no budget or no such line, a month isn't a month, no month is open, the months are none
    /// or repeat, it isn't exactly one of a valid percentage or an amount, or the line is an event line.</returns>
    public async Task<Result<SeasonalVariationBatchResult, BudgetError>> AddSeasonalVariationToBatchAsync(
        int year,
        SeasonalVariationBatchItem item,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Line? existing = budget.Lines.FirstOrDefault(l => l.Id.Value == item.LineId);
        IReadOnlyList<int> months = item.Request.Months ?? [];
        SeasonalVariation? identical = existing?.SeasonalVariations.FirstOrDefault(v => IsIdentical(v, months, item.Request));

        // An identical variation was valid when it was added, so only the months having passed since can refuse it
        if (existing is not null && identical is not null && !months.All(m => BudgetCalendar.StateOf(year, m, currentMonth) == BudgetMonthState.Frozen))
        {
            return new SeasonalVariationBatchResult(PlannedFromNow(year, existing, currentMonth, identical), false);
        }

        Money? amount = item.Request.Amount is { } rand ? Money.Create(rand, PlanCalculator.Currency).Value : null;
        Result<SeasonalVariation, BudgetError> added = budget.AddSeasonalVariation(
            new LineId(item.LineId),
            months,
            item.Request.Percent,
            amount,
            currentMonth);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        Line line = budget.Lines.Single(l => l.Id.Value == item.LineId);
        return new SeasonalVariationBatchResult(PlannedFromNow(year, line, currentMonth, added.Value), true);
    }

    private static bool IsIdentical(SeasonalVariation existing, IReadOnlyList<int> months, SeasonalVariationRequest request) =>
        existing.Percent == request.Percent
        && existing.Amount?.Amount == request.Amount
        && existing.Months.SequenceEqual(months.Distinct().Order());

    private static SeasonalVariationDto PlannedFromNow(int year, Line line, DateOnly currentMonth, SeasonalVariation variation) => ToDto(
        variation,
        line.Id,
        [
            .. line.PlannedAmounts
                .Where(p => BudgetCalendar.StateOf(year, p.Month, currentMonth) != BudgetMonthState.Frozen)
                .OrderBy(p => p.Month)
                .Select(p => new PlannedMonthDto(p.Month, p.Amount.Amount))
        ]);

    /// <summary>
    /// Removes a seasonal variation from a line, recalculating the line from the current month only. The removal and
    /// the recalculated planned amounts are saved together.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line's ID.</param>
    /// <param name="seasonalVariationId">The seasonal variation's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Success, or why it is refused: the year has no budget, or the budget has no such line or the line no
    /// such seasonal variation.</returns>
    public async Task<UnitResult<BudgetError>> RemoveSeasonalVariationAsync(
        int year,
        Guid lineId,
        Guid seasonalVariationId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> removed = budget.RemoveSeasonalVariation(
            new LineId(lineId),
            new SeasonalVariationId(seasonalVariationId),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Gets a year's plan.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The year's categories, lines and planned amounts, or <see langword="null"/> when the year has no
    /// budget.</returns>
    public async Task<PlanDto?> GetAsync(int year, CancellationToken cancellationToken)
    {
        Result<PlanDto, BudgetError> plan = await GetAsync(year, [], cancellationToken);
        return plan.IsSuccess ? plan.Value : null;
    }

    /// <summary>
    /// Gets a year's current version, as <see cref="GetBudgetAsync"/> returns it.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The version, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<string?> GetVersionAsync(int year, CancellationToken cancellationToken) =>
        await context.LoadBudgetAsync(year, cancellationToken) is { } budget ? context.VersionOf(budget) : null;

    private bool IsVersion(BudgetAggregate budget, string version) =>
        string.Equals(context.VersionOf(budget), version.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets a year's whole budget as the connector reads it: the plan, the triggers and the version, all from one load.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The budget, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<BudgetReadDto?> GetBudgetAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return null;
        }

        string version = context.VersionOf(budget);
        PlanDto plan = (await GetAsync(year, [], cancellationToken)).Value;
        IReadOnlyList<TriggerDto> triggers =
        [
            .. budget.Triggers
                .OrderBy(t => t.ExpectedMonth)
                .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => new TriggerDto(t.Id.Value, t.Name, t.ExpectedMonth, t.State))
        ];

        return new BudgetReadDto(plan.Year, plan.Categories, triggers, version);
    }

    /// <summary>
    /// Gets a year's plan, previewed with proposals switched on: the stored plan with the proposals' changes applied
    /// for open months, in memory. Nothing is saved. A proposal that conflicts with one switched on before it is
    /// reported as blocked and its changes are left out.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="proposalIds">The proposals switched on, first switched on first. None gives the stored plan.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The plan, or why it can't be read: the year has no budget, or the budget has no such proposal.</returns>
    public async Task<Result<PlanDto, BudgetError>> GetAsync(
        int year,
        IReadOnlyList<Guid> proposalIds,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        PlanPreview? preview = null;
        if (proposalIds.Count > 0)
        {
            Result<PlanPreview, BudgetError> previewed = budget.Preview(
                proposalIds.Select(id => new ProposalId(id)),
                BudgetCalendar.CurrentMonth(time.GetUtcNow()));
            if (previewed.IsFailure)
            {
                return previewed.Error;
            }

            preview = previewed.Value;
        }

        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        IReadOnlyDictionary<TriggerId, int> triggerMonths = budget.Triggers.ToDictionary(t => t.Id, t => t.ExpectedMonth);
        Dictionary<LineId, PreviewedLine> previewedLines = preview?.Lines.Where(l => !l.IsNew).ToDictionary(l => l.Id) ?? [];
        List<PreviewedLine> newLines = [.. preview?.Lines.Where(l => l.IsNew) ?? []];
        List<PlanCategoryDto> categories = [];
        Func<PercentageBase, string> baseNames = BudgetLineHandlers.BaseNames(budget);
        foreach (Category category in CategoryTree.InTreeOrder(budget.Categories))
        {
            categories.Add(ToDto(category, budget, triggerMonths, previewedLines, newLines, actuals, currentMonth, baseNames));
        }

        return new PlanDto(
            budget.Year,
            categories,
            preview?.Proposals.Select(ToDto).ToList(),
            preview is null
                ? [.. budget.Triggers.Select(ToDto)]
                : [.. preview.Triggers.Select(ToDto)]);
    }

    /// <summary>
    /// Gets a month of a year as a table: each line's planned and actual amounts, variance, year to date, judgement and
    /// text, grouped by line type, then each category and the net. Nothing is stored, because the judgements depend on
    /// the current month.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalIds">The proposals to preview, first switched on first. None, or <see langword="null"/>,
    /// gives the stored plan. A line a proposal changes plans the previewed amount, with the stored one beside it.</param>
    /// <returns>The month's table, or why it can't be read: the year has no budget, the month isn't a month, or the
    /// budget has no such proposal.</returns>
    public async Task<Result<MonthTableDto, BudgetError>> GetMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? proposalIds = null)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        PlanPreview? preview = null;
        if (proposalIds is { Count: > 0 })
        {
            Result<PlanPreview, BudgetError> previewed = budget.Preview(proposalIds.Select(id => new ProposalId(id)), currentMonth);
            if (previewed.IsFailure)
            {
                return previewed.Error;
            }

            preview = previewed.Value;
        }

        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        MonthTable table = MonthTable.Build(
            year,
            month,
            currentMonth,
            budget.Categories,
            budget.Lines,
            actuals,
            preview);

        return MonthTableDto.From(table);
    }

    private static PreviewProposalDto ToDto(PreviewedProposal proposal) => new(
        proposal.Id.Value,
        proposal.Name,
        proposal.IsBlocked,
        proposal.Conflict is { } conflict
            ? new ProposalConflictDto(
                conflict.ProposalId?.Value,
                conflict.ProposalName,
                conflict.LineId?.Value,
                conflict.LineName,
                conflict.Months,
                conflict.IsLoop,
                conflict.TriggerId?.Value,
                conflict.TriggerName)
            : null);

    private static PreviewTriggerDto ToDto(Trigger trigger) => new(
        new TriggerDto(trigger.Id.Value, trigger.Name, trigger.ExpectedMonth, trigger.State),
        null,
        trigger.Name,
        trigger.ExpectedMonth);

    private static PreviewTriggerDto ToDto(PreviewedTrigger trigger) => new(
        new TriggerDto(trigger.Id.Value, trigger.Name, trigger.ExpectedMonth, trigger.State),
        trigger.ProposalId?.Value,
        trigger.StoredName,
        trigger.StoredMonth);

    private static PlanCategoryDto ToDto(
        Category category,
        BudgetAggregate budget,
        IReadOnlyDictionary<TriggerId, int> triggerMonths,
        IReadOnlyDictionary<LineId, PreviewedLine> previewedLines,
        IReadOnlyList<PreviewedLine> newLines,
        Actuals actuals,
        DateOnly currentMonth,
        Func<PercentageBase, string> baseNames) => new(
        category.Id.Value,
        category.Name,
        category.ParentId?.Value,
        category.IsSetUp,
        [
            .. budget.Lines
                .Where(line => line.CategoryId == category.Id)
                .Select(line => ToDto(line, triggerMonths, previewedLines.GetValueOrDefault(line.Id), actuals, currentMonth, budget, baseNames))
                .Concat(newLines.Where(line => line.CategoryId == category.Id).Select(line => ToDto(line, triggerMonths, baseNames)))
                .OrderBy(line => line.Name, StringComparer.OrdinalIgnoreCase)
        ],
        UnsortedMonths(category, actuals),
        UnsortedIncomeMonths(category, actuals));

    private static IReadOnlyList<decimal?>? UnsortedMonths(Category category, Actuals actuals)
    {
        decimal?[] months = [.. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => actuals.UnsortedFor(category.Id, month))];
        return months.Any(m => m is not null) ? months : null;
    }

    private static IReadOnlyList<decimal?>? UnsortedIncomeMonths(Category category, Actuals actuals)
    {
        decimal?[] months =
        [
            .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                .Select(month => actuals.UnsortedIncomeFor(category.Id, month) is > 0m and var amount ? amount : (decimal?)null)
        ];
        return months.Any(m => m is not null) ? months : null;
    }

    private static PlanLineDto ToDto(Line line, IReadOnlyDictionary<TriggerId, int> triggerMonths, PreviewedLine? previewed, Actuals actuals, DateOnly currentMonth, BudgetAggregate budget, Func<PercentageBase, string> baseNames)
    {
        decimal[] months = new decimal[PlanCalculator.MonthsInYear];
        foreach (PlannedAmount planned in line.PlannedAmounts)
        {
            months[planned.Month - 1] = planned.Amount.Amount;
        }

        LineActual?[] lineActuals =
        [
            .. Enumerable.Range(1, PlanCalculator.MonthsInYear)
                .Select(month => actuals.ActualFor(line.Id, line.CategoryId, month, months[month - 1]))
        ];

        return new PlanLineDto(
            line.Id.Value,
            line.Name,
            line.Direction,
            previewed is null ? months : [.. previewed.Months.Select(m => m.Amount.Amount)],
            previewed is null ? months.Sum() : previewed.Months.Sum(m => m.Amount.Amount),
            YearlyDtos(previewed?.YearlyChanges ?? line.YearlyChanges, line.Id),
            ConditionalDtos(previewed?.ConditionalChanges ?? line.ConditionalChanges, line.Id, triggerMonths),
            previewed is null
                ? [.. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => ToMonthDto(line, month, triggerMonths, WorkedOutLayer(line, budget, month, currentMonth)))]
                : [.. previewed.Months.Select(ToMonthDto)],
            line.LineType,
            SeasonalDtos(previewed?.SeasonalVariations ?? line.SeasonalVariations, line.Id),
            previewed is null ? null : months,
            Actuals: [.. lineActuals.Select(a => a?.Amount)],
            StandIns: [.. lineActuals.Select(a => a?.IsStandIn ?? false)],
            Bands: [.. lineActuals.Select((actual, i) => BandOf(line.Direction, months[i], actual, BudgetCalendar.StateOf(budget.Year, i + 1, currentMonth)))],
            Payers: previewed is { Payers.Count: > 0 } && previewed.Payers.Any(p => p.IsProposed) ? ToPayersDtos(previewed) : null,
            TriggeredPayers: TriggeredPayersDtos(previewed?.TriggeredPayerChanges ?? line.TriggeredPayerChanges, line.Id, triggerMonths),
            TriggeredRentalShares: TriggeredSharesDtos(previewed?.TriggeredRentalShares ?? line.TriggeredRentalShares, line.Id, triggerMonths),
            Percentage: BudgetLineHandlers.ToDto(previewed is null ? line.Percentage : previewed.Percentage, baseNames),
            RentalShares: previewed is null ? null : ToRentalSharesDtos(previewed),
            Stored: new StoredChangesDto(
                line.Overrides.ToDictionary(o => o.Month, o => o.Amount.Amount),
                line.EventAmounts.ToDictionary(e => e.Month, e => e.Amount.Amount),
                YearlyDtos(line.YearlyChanges, line.Id),
                SeasonalDtos(line.SeasonalVariations, line.Id),
                ConditionalDtos(line.ConditionalChanges, line.Id, triggerMonths),
                TriggeredPayersDtos(line.TriggeredPayerChanges, line.Id, triggerMonths),
                TriggeredSharesDtos(line.TriggeredRentalShares, line.Id, triggerMonths)),
            Inflation: new LineInflationDto(budget.CanFollowInflation(line), line.FollowsInflation, RiseDtos(line, triggerMonths)),
            HomeLoan: budget.HomeLoan?.KindOf(line.Id),
            FollowsKnownTax: budget.FollowsKnownTax(line.Id),
            FollowsPackage: budget.PayUsing(line.Id) is PackagePay,
            FollowsHourlyRate: budget.PayUsing(line.Id) is HourlyPay);
    }

    // A corrected inflation leaves the frozen months as they were planned, so a rise shows from the first month planned at it,
    // and not at all when no month is
    private static IReadOnlyList<LineRiseDto> RiseDtos(Line line, IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
    [
        .. line.Changes.Select(change => (Month: FirstMonthOf(change, line, triggerMonths), change.Amount, change.Rise))
            .Concat(line.EventAmounts.Select(planned => (
                Month: line.PlannedAmounts.FirstOrDefault(p => p.Month == planned.Month && p.CalculatedAmount == planned.Amount)?.Month,
                planned.Amount,
                planned.Rise)))
            .Where(x => x.Month is not null && x.Rise?.Percent is not null)
            .OrderBy(x => x.Month)
            .Select(x => new LineRiseDto(x.Month!.Value, x.Amount.Amount, x.Rise!.From.Amount, x.Rise.Percent!.Value))
    ];

    private static int? FirstMonthOf(DatedChange change, Line line, IReadOnlyDictionary<TriggerId, int> triggerMonths)
    {
        int next = line.Changes.Where(other => other.Month > change.Month).Select(other => other.Month).DefaultIfEmpty(PlanCalculator.MonthsInYear + 1).Min();
        return Enumerable.Range(change.Month, next - change.Month)
            .Cast<int?>()
            .FirstOrDefault(month => line.PlannedAmounts.FirstOrDefault(p => p.Month == month) is { } planned
                && planned.CalculatedAmount.Amount == Math.Round(
                    PlanCalculator.BaselineFor(
                        line.Changes, line.YearlyChanges, line.ConditionalChanges, triggerMonths, line.SeasonalVariations, planned.Month).Amount,
                    2,
                    MidpointRounding.AwayFromZero));
    }

    private static IReadOnlyList<YearlyChangeDto> YearlyDtos(IEnumerable<YearlyChange> changes, LineId lineId) =>
        [.. changes.OrderBy(y => y.FromMonth).Select(y => ToDto(y, lineId, []))];

    private static IReadOnlyList<SeasonalVariationDto> SeasonalDtos(IEnumerable<SeasonalVariation> variations, LineId lineId) =>
        [.. variations.OrderBy(v => v.Months[0]).Select(v => ToDto(v, lineId, []))];

    // The database gives no order, so go by the month each change starts in, then by ID
    private static IReadOnlyList<ConditionalChangeDto> ConditionalDtos(
        IEnumerable<ConditionalChange> changes,
        LineId lineId,
        IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
        [
            .. changes
                .OrderBy(c => triggerMonths.GetValueOrDefault(c.TriggerId, PlanCalculator.MonthsInYear + 1))
                .ThenBy(c => c.Id.Value)
                .Select(c => ToDto(c, lineId, []))
        ];

    private static IReadOnlyList<TriggeredPayersDto> TriggeredPayersDtos(
        IEnumerable<TriggeredPayerChange> changes,
        LineId lineId,
        IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
        [
            .. changes
                .OrderBy(c => triggerMonths.GetValueOrDefault(c.TriggerId, PlanCalculator.MonthsInYear + 1))
                .ThenBy(c => c.Sequence)
                .Select(c => ToDto(c, lineId))
        ];

    private static IReadOnlyList<TriggeredRentalShareDto> TriggeredSharesDtos(
        IEnumerable<TriggeredRentalShare> shares,
        LineId lineId,
        IReadOnlyDictionary<TriggerId, int> triggerMonths) =>
        [
            .. shares
                .OrderBy(s => triggerMonths.GetValueOrDefault(s.TriggerId, PlanCalculator.MonthsInYear + 1))
                .ThenBy(s => s.Sequence)
                .Select(s => ToDto(s, lineId))
        ];

    internal static TriggeredPayersDto ToDto(TriggeredPayerChange change, LineId lineId) => new(
        change.Id.Value,
        lineId.Value,
        change.TriggerId.Value,
        [.. change.Payers.Select(payer => new PayerDto(payer.UserId.Value, payer.Percent))]);

    internal static TriggeredRentalShareDto ToDto(TriggeredRentalShare share, LineId lineId) => new(
        share.Id.Value,
        lineId.Value,
        share.TriggerId.Value,
        share.RentalUnitId.Value,
        share.Percent);

    // Only a recorded actual is judged: a stand-in or nothing is not known yet, and an open month shows what is certain
    private static VarianceBand BandOf(LineDirection direction, decimal planned, LineActual? actual, BudgetMonthState state)
    {
        if (actual is not { IsStandIn: false } recorded)
        {
            return VarianceBand.NotKnown;
        }

        return state switch
        {
            BudgetMonthState.Frozen => VarianceBands.Judge(direction, planned, recorded.Amount),
            BudgetMonthState.Current => VarianceBands.JudgeCurrentMonth(direction, planned, recorded.Amount),
            _ => VarianceBand.NotKnown
        };
    }

    // A new line a switched-on proposal stages: it has none of the plan's own changes, and planned nothing before
    private static PlanLineDto ToDto(PreviewedLine line, IReadOnlyDictionary<TriggerId, int> triggerMonths, Func<PercentageBase, string> baseNames) => new(
        line.Id.Value,
        line.Name,
        line.Direction,
        [.. line.Months.Select(m => m.Amount.Amount)],
        line.Months.Sum(m => m.Amount.Amount),
        YearlyDtos(line.YearlyChanges, line.Id),
        ConditionalDtos(line.ConditionalChanges, line.Id, triggerMonths),
        [.. line.Months.Select(ToMonthDto)],
        line.LineType,
        SeasonalDtos(line.SeasonalVariations, line.Id),
        [.. line.Months.Select(m => m.StoredAmount.Amount)],
        line.ProposalId?.Value,
        Payers: ToPayersDtos(line),
        TriggeredPayers: TriggeredPayersDtos(line.TriggeredPayerChanges, line.Id, triggerMonths),
        TriggeredRentalShares: TriggeredSharesDtos(line.TriggeredRentalShares, line.Id, triggerMonths),
        Percentage: BudgetLineHandlers.ToDto(line.Percentage, baseNames),
        RentalShares: ToRentalSharesDtos(line));

    private static IReadOnlyList<PlanPayersDto> ToPayersDtos(PreviewedLine line) =>
        [.. line.Payers.Select(p => new PlanPayersDto(p.Month, [.. p.Payers.Select(payer => new PayerDto(payer.UserId.Value, payer.Percent))], p.IsProposed))];

    private static IReadOnlyList<PlanRentalSharesDto>? ToRentalSharesDtos(PreviewedLine line) =>
        line.RentalShares.Count == 0
            ? null
            : [.. line.RentalShares.Select(m => new PlanRentalSharesDto(m.Month, [.. m.Shares.Select(s => new RentalUnitShareDto(s.RentalUnitId.Value, s.Percent))]))];

    private static PlanMonthDto ToMonthDto(PreviewedMonth month) => new(
        month.Month,
        [.. month.Layers.Select(l => l.ToString())],
        month.CalculatedAmount?.Amount,
        month.IsProposed);

    // The open months of a percentage line, the home loan's interest and capital, a tax that follows a known tax, the cash and funds of a package, and the pay of an hourly rate are worked out; frozen months keep
    // what they planned
    private static PlanLayer? WorkedOutLayer(Line line, BudgetAggregate budget, int month, DateOnly currentMonth) =>
        BudgetCalendar.StateOf(budget.Year, month, currentMonth) == BudgetMonthState.Frozen ? null
        : budget.HomeLoan?.WorksOut(line.Id, new DateOnly(budget.Year, month, 1)) == true ? PlanLayer.HomeLoan
        : budget.FollowsKnownTax(line.Id) ? PlanLayer.WorkedOut
        : budget.PayUsing(line.Id) is { } pay ? pay.WorksOut(line.Id, month) ? PlanLayer.WorkedOut : null
        : line.Percentage is not null ? PlanLayer.Percentage
        : null;

    private static PlanMonthDto ToMonthDto(Line line, int month, IReadOnlyDictionary<TriggerId, int> triggerMonths, PlanLayer? worked)
    {
        IReadOnlyCollection<EventAmount>? eventAmounts = line.LineType == LineType.Event ? line.EventAmounts : null;
        bool overridden = line.Overrides.Any(o => o.Month == month);
        PlannedAmount? planned = line.PlannedAmounts.FirstOrDefault(p => p.Month == month);
        return new PlanMonthDto(
            month,
            [
                .. PlanCalculator
                    .LayersFor(line.Changes, line.YearlyChanges, line.ConditionalChanges, triggerMonths, line.Overrides, eventAmounts, month, line.SeasonalVariations, workedOut: worked)
                    .Select(l => l.ToString())
            ],
            overridden ? planned?.CalculatedAmount.Amount : null);
    }

    private static SeasonalVariationDto ToDto(SeasonalVariation variation, LineId lineId, IReadOnlyList<PlannedMonthDto> plannedMonths) => new(
        variation.Id.Value,
        lineId.Value,
        variation.Months,
        variation.Percent,
        variation.Amount?.Amount,
        plannedMonths);

    private static ConditionalChangeDto ToDto(ConditionalChange conditional, LineId lineId, IReadOnlyList<PlannedMonthDto> months) => new(
        conditional.Id.Value,
        lineId.Value,
        conditional.TriggerId.Value,
        conditional.Percent,
        conditional.Amount?.Amount,
        months);

    private static YearlyChangeDto ToDto(YearlyChange yearly, LineId lineId, IReadOnlyList<PlannedMonthDto> months) => new(
        yearly.Id.Value,
        lineId.Value,
        yearly.FromMonth,
        yearly.Percent,
        yearly.Amount?.Amount,
        months);

    private static YearlyChangeDto ToDto(YearlyChange yearly, Line line, DateOnly currentMonth, int year) => ToDto(
        yearly,
        line.Id,
        [
            .. line.PlannedAmounts
                .Where(p => BudgetCalendar.StateOf(year, p.Month, currentMonth) != BudgetMonthState.Frozen)
                .OrderBy(p => p.Month)
                .Select(p => new PlannedMonthDto(p.Month, p.Amount.Amount))
        ]);
}
