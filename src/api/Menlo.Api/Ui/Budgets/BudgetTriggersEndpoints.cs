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
/// The side rail's Triggers section: add a trigger, rename or move it, mark it as happened or put it back, and remove it.
/// While the member works on a proposal, adding and changing go into it, marking is refused, because it records a fact, and
/// so is removing. Every action calls the handler behind the JSON endpoint and raises <see cref="UiEvents.BudgetChanged"/>, so the frame reloads
/// its list.
/// </summary>
internal static class BudgetTriggersEndpoints
{
    public static RouteGroupBuilder MapBudgetTriggerPages(this RouteGroupBuilder budgets)
    {
        budgets.MapPost("{year:int}/triggers", Add);
        budgets.MapGet("{year:int}/triggers/{triggerId:guid}", Row);
        budgets.MapGet("{year:int}/triggers/{triggerId:guid}/edit", EditForm);
        budgets.MapPut("{year:int}/triggers/{triggerId:guid}", Update);
        budgets.MapDelete("{year:int}/triggers/{triggerId:guid}", Remove);
        budgets.MapPost("{year:int}/triggers/{triggerId:guid}/realize", Realize);
        budgets.MapPost("{year:int}/triggers/{triggerId:guid}/not-happened", NotHappened);
        budgets.MapPost("{year:int}/triggers/folded/{foldedTriggerId:guid}/not-happened", FoldedNotHappened);

        return budgets;
    }

    private static async Task<IResult> Add(
        int year,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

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
            Result<string, BudgetError> added = work.Proposal is { } working
                ? (await proposalHandlers.StageAsync(
                        year,
                        working.Id,
                        new StageProposalChangeRequest(ProposalChangeKind.NewTrigger, Month: month, Name: name),
                        cancellationToken))
                    .Map(change => $"Staged {change.Name} into {working.Name}.")
                : (await handlers.AddAsync(year, new AddTriggerRequest(name, month), cancellationToken))
                    .Map(trigger => $"Added {trigger.Name}.");
            if (added.IsSuccess)
            {
                return Saved(context, added.Value);
            }

            if (added.Error is BudgetNotFoundError or ProposalNotFoundError)
            {
                return Gone(context, added.Error);
            }

            errors = ErrorsFor(added.Error);
        }

        return Render.Invalid<BudgetTriggerAddForm>(BudgetTriggerAddFormModel.For(year, currentMonth, name, monthText, errors));
    }

    // The row as the list shows it, previewed with the proposals switched on and the one being worked on
    private static async Task<IResult> Row(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        BudgetPageState state = await BudgetWork.PageAsync(context, year, planHandlers, proposalHandlers, cancellationToken);
        PreviewTriggerDto? trigger = Find(state.Plan, triggerId);

        return trigger is null
            ? Gone(context, Missing(year, triggerId, state.Plan))
            : Render.Fragment<BudgetTriggerRow>(
                BudgetTriggerItem.For(year, trigger, BudgetCalendar.CurrentMonth(time.GetUtcNow()), state.Work.Proposal?.Id));
    }

    private static async Task<IResult> EditForm(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, _) = await BudgetWork.PlanAsync(context, year, planHandlers, proposalHandlers, cancellationToken);
        PreviewTriggerDto? trigger = Find(plan, triggerId);

        return trigger is null
            ? Gone(context, Missing(year, triggerId, plan))
            : Render.Fragment<BudgetTriggerEditForm>(
                BudgetTriggerEditFormModel.For(year, trigger.Trigger, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> Update(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string name = form["name"].ToString();
        string monthText = form["month"].ToString();

        (PlanDto? plan, BudgetWorkState work) = await BudgetWork.PlanAsync(context, year, planHandlers, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        PreviewTriggerDto? trigger = Find(plan, triggerId);
        if (trigger is null)
        {
            return Gone(context, Missing(year, triggerId, plan));
        }

        FormErrors errors = FormErrors.None;
        if (!TryMonth(monthText, out int month))
        {
            errors = errors.Add("month", "Choose the month it is expected in.");
        }

        if (errors.IsValid)
        {
            // A month that has passed can't be chosen again, so only a month that differs is sent as a move
            Result<string, BudgetError> updated = work.Proposal is { } working
                ? await StageUpdateAsync(year, trigger, name, month, working, proposalHandlers, cancellationToken)
                : (await handlers.UpdateAsync(
                        year,
                        triggerId,
                        new UpdateTriggerRequest(name, month == trigger.Trigger.ExpectedMonth ? null : month),
                        cancellationToken))
                    .Map(saved => $"Saved {saved.Name}.");
            if (updated.IsSuccess)
            {
                return Saved(context, updated.Value);
            }

            if (updated.Error is BudgetNotFoundError or ProposalNotFoundError or TriggerNotFoundError)
            {
                return Gone(context, updated.Error);
            }

            errors = ErrorsFor(updated.Error);
        }

        return Render.Invalid<BudgetTriggerEditForm>(
            BudgetTriggerEditFormModel.For(year, trigger.Trigger, currentMonth, name, monthText, errors));
    }

    // Stages what differs from the plan's trigger. A form set back to what the plan has takes the staged change out, as
    // there is nothing left for it to change; a trigger new in the proposal is changed itself.
    private static async Task<Result<string, BudgetError>> StageUpdateAsync(
        int year,
        PreviewTriggerDto trigger,
        string name,
        int month,
        ProposalDto working,
        BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        string? newName = name.Trim() == trigger.StoredName ? null : name;
        int? newMonth = month == trigger.StoredMonth ? null : month;
        if (newName is null && newMonth is null)
        {
            ProposalChangeDto? staged = working.Changes?.FirstOrDefault(change =>
                change.Kind == ProposalChangeKind.TriggerChange && change.TriggerId == trigger.Trigger.Id);
            if (staged is null)
            {
                return new InvalidProposalChangeError($"Nothing changed, so nothing was staged into {working.Name}.");
            }

            UnitResult<BudgetError> takenOut = await proposalHandlers.TakeOutAsync(year, working.Id, staged.Id, cancellationToken);
            return takenOut.IsSuccess
                ? $"{trigger.StoredName} is as the plan has it again."
                : Result.Failure<string, BudgetError>(takenOut.Error);
        }

        Result<ProposalChangeDto, BudgetError> change = await proposalHandlers.StageAsync(
            year,
            working.Id,
            new StageProposalChangeRequest(ProposalChangeKind.TriggerChange, Month: newMonth, TriggerId: trigger.Trigger.Id, Name: newName),
            cancellationToken);

        return change.Map(saved => $"Staged {saved.Name ?? trigger.StoredName} into {working.Name}.");
    }

    private static async Task<IResult> Realize(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        if (await RefusedAsync(context, year, BudgetWork.CantMark, proposalHandlers, cancellationToken) is { } refused)
        {
            return refused;
        }

        Result<TriggerDto, BudgetError> realized = await handlers.RealizeAsync(year, triggerId, cancellationToken);

        return realized.IsSuccess
            ? Saved(context, $"{realized.Value.Name} has happened.")
            : Gone(context, realized.Error);
    }

    private static async Task<IResult> NotHappened(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        if (await RefusedAsync(context, year, BudgetWork.CantMark, proposalHandlers, cancellationToken) is { } refused)
        {
            return refused;
        }

        Result<TriggerPutBackDto, BudgetError> unrealized = await handlers.UnrealizeAsync(year, triggerId, cancellationToken);

        return unrealized.IsSuccess
            ? Saved(
                context,
                unrealized.Value.NextYear is { } nextYear
                    ? $"{unrealized.Value.Trigger.Name} is expected again, here and in {nextYear}."
                    : $"{unrealized.Value.Trigger.Name} is expected again.")
            : Gone(context, unrealized.Error);
    }

    private static async Task<IResult> FoldedNotHappened(
        int year,
        Guid foldedTriggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        if (await RefusedAsync(context, year, BudgetWork.CantMark, proposalHandlers, cancellationToken) is { } refused)
        {
            return refused;
        }

        Result<TriggerDto, BudgetError> unfolded = await handlers.UnfoldAsync(year, foldedTriggerId, cancellationToken);
        if (unfolded.IsSuccess)
        {
            return Saved(context, $"{unfolded.Value.Name} is expected again.");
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

    private static async Task<IResult> Remove(
        int year,
        Guid triggerId,
        HttpContext context,
        [FromServices] BudgetTriggerHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        if (await RefusedAsync(context, year, BudgetWork.CantRemoveTrigger, proposalHandlers, cancellationToken) is { } refused)
        {
            return refused;
        }

        string? name = (await handlers.ListAsync(year, cancellationToken))?.FirstOrDefault(trigger => trigger.Id == triggerId)?.Name;
        UnitResult<BudgetError> removed = await handlers.RemoveAsync(year, triggerId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Saved(context, $"Removed {name}.");
        }

        // Something still follows it: the list is as it was, so only the reason shows
        return removed.Error is TriggerHasEffectsError
            ? new HxResponse()
                .Toast(removed.Error.Message, MnlTone.Error)
                .NoContent(context)
            : Gone(context, removed.Error);
    }

    // A proposal can't hold a mark, which records a fact, or a removal: why it is refused while the member works on one,
    // or null when they work on the plan
    private static async Task<IResult?> RefusedAsync(
        HttpContext context,
        int year,
        Func<ProposalDto, string> reason,
        BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);

        return work switch
        {
            { Lost: true } => BudgetWork.Lost(context),
            { Proposal: { } working } => new HxResponse()
                .Toast(reason(working), MnlTone.Error)
                .NoContent(context),
            _ => null
        };
    }

    private static PreviewTriggerDto? Find(PlanDto? plan, Guid triggerId) =>
        plan?.Triggers?.FirstOrDefault(t => t.Trigger.Id == triggerId);

    private static BudgetError Missing(int year, Guid triggerId, PlanDto? plan) =>
        plan is null ? new BudgetNotFoundError(year) : new TriggerNotFoundError(new TriggerId(triggerId));

    private static bool TryMonth(string text, out int month) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out month) && month is >= 1 and <= 12;

    private static IResult Saved(HttpContext context, string message) =>
        new HxResponse()
            .Toast(message)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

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
