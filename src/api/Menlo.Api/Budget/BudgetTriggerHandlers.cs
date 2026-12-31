using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with a budget's triggers: add one, move or rename it, mark it as happened, remove it, and list
/// them. The JSON endpoints call these, and so will the budget page.
/// </summary>
public sealed class BudgetTriggerHandlers(IBudgetContext context, TimeProvider time)
{
    /// <summary>
    /// Adds a trigger that is still expected.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The trigger's name and expected month.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The new trigger, or why it is refused: the year has no budget, the name is blank or too long, or the
    /// month isn't a month or is before the current month.</returns>
    public async Task<Result<TriggerDto, BudgetError>> AddAsync(
        int year,
        AddTriggerRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Trigger, BudgetError> added = budget.AddTrigger(
            request.Name,
            request.ExpectedMonth,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (added.IsFailure)
        {
            return added.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(added.Value);
    }

    /// <summary>
    /// Renames a trigger, moves it to another month, or both.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="triggerId">The trigger's ID.</param>
    /// <param name="request">What to change.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The changed trigger, or why it is refused: the year has no budget or no such trigger, the name is blank
    /// or too long, or the month isn't a month or is before the current month.</returns>
    public async Task<Result<TriggerDto, BudgetError>> UpdateAsync(
        int year,
        Guid triggerId,
        UpdateTriggerRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Trigger, BudgetError> updated = budget.UpdateTrigger(
            new TriggerId(triggerId),
            request.Name,
            request.ExpectedMonth,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(updated.Value);
    }

    /// <summary>
    /// Marks a trigger as happened.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="triggerId">The trigger's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The trigger, or why it is refused: the year has no budget or no such trigger.</returns>
    public async Task<Result<TriggerDto, BudgetError>> RealizeAsync(
        int year,
        Guid triggerId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Trigger, BudgetError> realized = budget.RealizeTrigger(new TriggerId(triggerId));
        if (realized.IsFailure)
        {
            return realized.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(realized.Value);
    }

    /// <summary>
    /// Puts a trigger that has happened back to expected. When next year's budget holds a record of the trigger as
    /// folded into it at year copy, that is reversed too, and both budgets are saved together, or neither. Only the
    /// triggers page calls it: the JSON API and the connector have no way to put a trigger back.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="triggerId">The trigger's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The trigger and the year reversed with it, or why it is refused: the year has no budget or no such
    /// trigger, or the year is closed. A budget someone else changed since it was loaded refuses the save, and neither is saved.</returns>
    public async Task<Result<TriggerPutBackDto, BudgetError>> UnrealizeAsync(
        int year,
        Guid triggerId,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Result<Trigger, BudgetError> unrealized = budget.UnrealizeTrigger(new TriggerId(triggerId), currentMonth);
        if (unrealized.IsFailure)
        {
            return unrealized.Error;
        }

        int? reversed = null;
        BudgetAggregate? next = await FindAsync(year + 1, cancellationToken);
        FoldedTrigger? folded = next?.FoldedTriggers.FirstOrDefault(f => f.SourceTriggerId == new TriggerId(triggerId));
        if (next is not null && folded is not null)
        {
            Result<Trigger, BudgetError> unfolded = next.UnfoldTrigger(folded.Id, currentMonth);
            if (unfolded.IsFailure)
            {
                return unfolded.Error;
            }

            reversed = next.Year;
        }

        // One save writes both budgets in one transaction, each against the version it was loaded at
        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        return new TriggerPutBackDto(ToDto(unrealized.Value), reversed);
    }

    /// <summary>
    /// Puts back a trigger year copy folded into a year's budget, so it is expected again there. For a trigger chosen as
    /// happened when the budget was copied.
    /// </summary>
    /// <param name="year">The calendar year of the budget that holds the record.</param>
    /// <param name="foldedTriggerId">The folded trigger's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The expected trigger, or why it is refused: the year has no budget or no such folded trigger, the year is
    /// closed. A budget someone else changed since it was loaded refuses the save.</returns>
    public async Task<Result<TriggerDto, BudgetError>> UnfoldAsync(
        int year,
        Guid foldedTriggerId,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Trigger, BudgetError> unfolded = budget.UnfoldTrigger(
            new FoldedTriggerId(foldedTriggerId),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (unfolded.IsFailure)
        {
            return unfolded.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        return ToDto(unfolded.Value);
    }

    /// <summary>
    /// Removes a trigger.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="triggerId">The trigger's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>Nothing on success, or why it is refused: the year has no budget or no such trigger.</returns>
    public async Task<UnitResult<BudgetError>> RemoveAsync(int year, Guid triggerId, CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> removed = budget.RemoveTrigger(new TriggerId(triggerId));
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
    /// Lists a year's triggers.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The triggers, earliest month first, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<IReadOnlyList<TriggerDto>?> ListAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);

        return budget?.Triggers
            .OrderBy(t => t.ExpectedMonth)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToDto)
            .ToList();
    }

    /// <summary>
    /// Lists the triggers year copy folded into a year's budget, earliest month first.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The folded triggers, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<IReadOnlyList<FoldedTriggerDto>?> ListFoldedAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);

        return budget?.FoldedTriggers
            .OrderBy(f => f.ExpectedMonth)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new FoldedTriggerDto(f.Id.Value, f.Name, f.ExpectedMonth))
            .ToList();
    }

    /// <summary>
    /// Finds a trigger of the budget by name, as it is loaded now: trimmed, ignoring case.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="name">The trigger's name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The trigger, or <see langword="null"/> when the year has no budget or no trigger has that name.</returns>
    public async Task<TriggerDto?> FindByNameAsync(int year, string? name, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        Trigger? found = budget?.Triggers.FirstOrDefault(t => string.Equals(t.Name.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase));
        return found is null ? null : ToDto(found);
    }

    private Task<BudgetAggregate?> FindAsync(int year, CancellationToken cancellationToken) =>
        context.LoadBudgetAsync(year, cancellationToken);

    private static TriggerDto ToDto(Trigger trigger) => new(trigger.Id.Value, trigger.Name, trigger.ExpectedMonth, trigger.State);
}
