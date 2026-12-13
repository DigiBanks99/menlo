using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The side rail's Triggers section: add a trigger, rename or move it, and mark it as happened or put it back. Every action calls
/// the handler behind the JSON endpoint and raises <see cref="UiEvents.BudgetChanged"/>, so the frame reloads its list.
/// </summary>
internal static class BudgetTriggersEndpoints
{
    public static RouteGroupBuilder MapBudgetTriggerPages(this RouteGroupBuilder budgets)
    {
        budgets.MapPost("{year:int}/triggers", Add);
        budgets.MapGet("{year:int}/triggers/{triggerId:guid}", Row);
        budgets.MapGet("{year:int}/triggers/{triggerId:guid}/edit", EditForm);
        budgets.MapPut("{year:int}/triggers/{triggerId:guid}", Update);
        budgets.MapPost("{year:int}/triggers/{triggerId:guid}/realize", Realize);
        budgets.MapPost("{year:int}/triggers/{triggerId:guid}/not-happened", NotHappened);
        budgets.MapPost("{year:int}/triggers/folded/{foldedTriggerId:guid}/not-happened", FoldedNotHappened);

        return budgets;
    }

    private static async Task<IResult> Add(
        int year,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string name = form["name"].ToString();
        string monthText = form["month"].ToString();

        FormErrors errors = FormErrors.None;
        int month = 0;
        if (!TryMonth(monthText, out month))
        {
            errors = errors.Add("month", "Choose the month it is expected in.");
        }

        if (errors.IsValid)
        {
            Result<TriggerDto, BudgetError> added = await handlers.AddAsync(year, new AddTriggerRequest(name, month), cancellationToken);
            if (added.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Added {added.Value.Name}.")
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            if (added.Error is BudgetNotFoundError)
            {
                return Gone(context, added.Error);
            }

            errors = ErrorsFor(added.Error);
        }

        return Render.Invalid<BudgetTriggerAddForm>(BudgetTriggerAddFormModel.For(year, currentMonth, name, monthText, errors));
    }

    private static async Task<IResult> Row(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (TriggerDto? trigger, BudgetError? missing) = await FindAsync(year, triggerId, handlers, cancellationToken);

        return trigger is null
            ? Gone(context, missing!)
            : Render.Fragment<BudgetTriggerRow>(BudgetTriggerItem.For(year, trigger, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> EditForm(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (TriggerDto? trigger, BudgetError? missing) = await FindAsync(year, triggerId, handlers, cancellationToken);

        return trigger is null
            ? Gone(context, missing!)
            : Render.Fragment<BudgetTriggerEditForm>(
                BudgetTriggerEditFormModel.For(year, trigger, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> Update(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string name = form["name"].ToString();
        string monthText = form["month"].ToString();

        (TriggerDto? trigger, BudgetError? missing) = await FindAsync(year, triggerId, handlers, cancellationToken);
        if (trigger is null)
        {
            return Gone(context, missing!);
        }

        FormErrors errors = FormErrors.None;
        if (!TryMonth(monthText, out int month))
        {
            errors = errors.Add("month", "Choose the month it is expected in.");
        }

        if (errors.IsValid)
        {
            // A month that has passed can't be chosen again, so only a month that differs is sent as a move
            int? moveTo = month == trigger.ExpectedMonth ? null : month;
            Result<TriggerDto, BudgetError> updated = await handlers.UpdateAsync(
                year,
                triggerId,
                new UpdateTriggerRequest(name, moveTo),
                cancellationToken);
            if (updated.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved {updated.Value.Name}.")
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            if (updated.Error is BudgetNotFoundError or TriggerNotFoundError)
            {
                return Gone(context, updated.Error);
            }

            errors = ErrorsFor(updated.Error);
        }

        return Render.Invalid<BudgetTriggerEditForm>(BudgetTriggerEditFormModel.For(year, trigger, currentMonth, name, monthText, errors));
    }

    private static async Task<IResult> Realize(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggerDto, BudgetError> realized = await handlers.RealizeAsync(year, triggerId, cancellationToken);

        return realized.IsSuccess
            ? new HxResponse()
                .Toast($"{realized.Value.Name} has happened.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, realized.Error);
    }

    private static async Task<IResult> NotHappened(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggerPutBackDto, BudgetError> unrealized = await handlers.UnrealizeAsync(year, triggerId, cancellationToken);

        return unrealized.IsSuccess
            ? new HxResponse()
                .Toast(unrealized.Value.NextYear is { } nextYear
                    ? $"{unrealized.Value.Trigger.Name} is expected again, here and in {nextYear}."
                    : $"{unrealized.Value.Trigger.Name} is expected again.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, unrealized.Error);
    }

    private static async Task<IResult> FoldedNotHappened(
        int year,
        Guid foldedTriggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<TriggerDto, BudgetError> unfolded = await handlers.UnfoldAsync(year, foldedTriggerId, cancellationToken);
        if (unfolded.IsSuccess)
        {
            return new HxResponse()
                .Toast($"{unfolded.Value.Name} is expected again.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        if (unfolded.Error is BudgetNotFoundError or TriggerNotFoldedError)
        {
            // The year or the entry has gone: say so, reload the lists, and answer 404
            new HxResponse()
                .Toast(unfolded.Error.Message, MnlTone.Error)
                .Raise(UiEvents.BudgetChanged)
                .Apply(context.Response);

            return Results.NotFound();
        }

        return Gone(context, unfolded.Error);
    }

    private static async Task<(TriggerDto? Trigger, BudgetError? Missing)> FindAsync(
        int year,
        Guid triggerId,
        BudgetTriggerHandlers handlers,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<TriggerDto>? triggers = await handlers.ListAsync(year, cancellationToken);
        if (triggers is null)
        {
            return (null, new BudgetNotFoundError(year));
        }

        TriggerDto? trigger = triggers.FirstOrDefault(t => t.Id == triggerId);

        return trigger is null ? (null, new TriggerNotFoundError(new TriggerId(triggerId))) : (trigger, null);
    }

    private static bool TryMonth(string text, out int month) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out month) && month is >= 1 and <= 12;

    // The trigger or budget has gone: say why and reload the frame, so the list catches up
    private static IResult Gone(HttpContext context, BudgetError error) =>
        new HxResponse()
            .Toast(error.Message, MnlTone.Error)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidTriggerNameError => FormErrors.None.Add("name", error.Message),
        TriggerMonthFrozenError or InvalidMonthError => FormErrors.None.Add("month", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
