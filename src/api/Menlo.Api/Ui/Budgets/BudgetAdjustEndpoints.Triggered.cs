using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Utilities;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using static Menlo.Api.Ui.Budgets.BudgetResponses;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The Adjust panel's "Who pays once something happens" and "Rental share once something happens". Each saves through the
/// plan's own handlers, or stages into the proposal being worked on. A new trigger and the change that follows it are one
/// save, so a refused change leaves no trigger behind.
/// </summary>
internal static partial class BudgetAdjustEndpoints
{
    private static async Task<IResult> TriggeredPayersForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetLineHandlers lineHandlers,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, _, _) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = TriggersOf(plan);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());

        // The form starts from who pays now, as the dated one does
        IReadOnlyList<BudgetLinePayerInput> rows = BudgetAdjustSplit.InEffect(
            line,
            await lineHandlers.GetLineAsync(year, lineId, cancellationToken),
            BudgetPlanFormModel.OpenMonths(year, currentMonth).FirstOrDefault(1));

        return Render.Fragment<BudgetAdjustTriggeredPayersForm>(BudgetAdjustTriggeredPayersFormModel.For(
            year,
            line,
            triggers,
            await memberHandlers.ListAsync(cancellationToken),
            BudgetAdjustTriggerChoice.For(year, triggers, currentMonth),
            rows));
    }

    private static async Task<IResult> TriggeredPayers(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] BudgetTriggerHandlers triggerHandlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = TriggersOf(plan);
        BudgetAdjustTriggerChoice choice = ChoiceOf(year, form, triggers, time);
        IReadOnlyList<BudgetLinePayerInput> rows = BudgetAdjustSplit.RowsFrom(form);
        (bool isNew, Guid triggerId, int newMonth, FormErrors errors) =
            TriggerOf(form["trigger"].ToString(), choice.NewName, form["newMonth"].ToString(), triggers, FormErrors.None);

        (List<PayerDto> payers, string? payersProblem) = BudgetLineInput.PayersOf(rows);
        if (payersProblem is not null)
        {
            errors = errors.Add(BudgetAdjustSplit.PayersKey, payersProblem);
        }

        if (errors.IsValid)
        {
            string followed = isNew ? choice.NewName.Trim() : triggers.Single(t => t.Id == triggerId).Name;
            BudgetError? refused = working is not null
                ? await StageFollowingAsync(
                    year,
                    working,
                    isNew ? new AddTriggerRequest(choice.NewName, newMonth) : null,
                    trigger => new StageProposalChangeRequest(ProposalChangeKind.TriggeredPayers, lineId, TriggerId: trigger ?? triggerId, Payers: payers),
                    proposalHandlers,
                    cancellationToken)
                : await AddFollowingAsync(
                    year,
                    isNew ? new AddTriggerRequest(choice.NewName, newMonth) : null,
                    async trigger => (await planHandlers.AddTriggeredPayersAsync(
                        year,
                        lineId,
                        new TriggeredPayersRequest(trigger ?? triggerId, payers),
                        cancellationToken)).Match(_ => (BudgetError?)null, error => error),
                    triggerHandlers,
                    cancellationToken);
            switch (refused)
            {
                case null:
                    return working is not null
                        ? Staged(context, $"Staged who pays for {line.Name} once {followed} happens into {working.Name}.")
                        : Saved(context, $"Saved who pays for {line.Name} once {followed} happens.");
                case BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError:
                    return Gone(context, refused);
                case InvalidPayersError or PayerNotAMemberError:
                    errors = errors.Add(BudgetAdjustSplit.PayersKey, refused.Message);
                    break;
                default:
                    errors = ConditionalErrorsFor(refused);
                    break;
            }
        }

        return Render.Invalid<BudgetAdjustTriggeredPayersForm>(BudgetAdjustTriggeredPayersFormModel.For(
            year,
            line,
            triggers,
            await memberHandlers.ListAsync(cancellationToken),
            choice,
            rows,
            errors));
    }

    private static async Task<IResult> RemoveTriggeredPayers(
        int year,
        Guid lineId,
        Guid effectId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        string what = $"the who-pays change on {line.Name} that follows a trigger";
        if (working is not null)
        {
            return await RemoveInProposalAsync(
                context,
                year,
                line,
                working,
                new RemovedChangeDto(ProposalChangeKind.TriggeredPayers, Id: effectId),
                what,
                proposalHandlers,
                cancellationToken);
        }

        UnitResult<BudgetError> removed = await planHandlers.RemoveTriggeredPayersAsync(year, lineId, effectId, cancellationToken);
        return removed.IsSuccess ? Saved(context, $"Removed {what}.") : Gone(context, removed.Error);
    }

    private static async Task<IResult> TriggeredRentalShareForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] RentalUnitHandlers rentalUnitHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, _, _) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = TriggersOf(plan);
        return Render.Fragment<BudgetAdjustTriggeredRentalShareForm>(BudgetAdjustTriggeredRentalShareFormModel.For(
            year,
            line,
            triggers,
            await rentalUnitHandlers.ListAsync(cancellationToken),
            BudgetAdjustTriggerChoice.For(year, triggers, BudgetCalendar.CurrentMonth(time.GetUtcNow()))));
    }

    private static async Task<IResult> TriggeredRentalShare(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] BudgetTriggerHandlers triggerHandlers,
        [FromServices] RentalUnitHandlers rentalUnitHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = TriggersOf(plan);
        BudgetAdjustTriggerChoice choice = ChoiceOf(year, form, triggers, time);
        string unitText = form["rentalUnitId"].ToString();
        string percentText = form["percent"].ToString().Trim();
        (bool isNew, Guid triggerId, int newMonth, FormErrors errors) =
            TriggerOf(form["trigger"].ToString(), choice.NewName, form["newMonth"].ToString(), triggers, FormErrors.None);
        (Guid unitId, decimal percent, errors) = RentalShareOf(unitText, percentText, errors);

        if (errors.IsValid)
        {
            string followed = isNew ? choice.NewName.Trim() : triggers.Single(t => t.Id == triggerId).Name;
            BudgetError? refused = working is not null
                ? await StageFollowingAsync(
                    year,
                    working,
                    isNew ? new AddTriggerRequest(choice.NewName, newMonth) : null,
                    trigger => new StageProposalChangeRequest(
                        ProposalChangeKind.TriggeredRentalShare,
                        lineId,
                        Percent: percent,
                        TriggerId: trigger ?? triggerId,
                        RentalUnitId: unitId),
                    proposalHandlers,
                    cancellationToken)
                : await AddFollowingAsync(
                    year,
                    isNew ? new AddTriggerRequest(choice.NewName, newMonth) : null,
                    async trigger => (await planHandlers.AddTriggeredRentalShareAsync(
                        year,
                        lineId,
                        new TriggeredRentalShareRequest(trigger ?? triggerId, unitId, percent),
                        cancellationToken)).Match(_ => (BudgetError?)null, error => error),
                    triggerHandlers,
                    cancellationToken);
            switch (refused)
            {
                case null:
                    return working is not null
                        ? Staged(context, $"Staged the rental share of {line.Name} once {followed} happens into {working.Name}.")
                        : Saved(context, $"Saved the rental share of {line.Name} once {followed} happens.");
                case BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError:
                    return Gone(context, refused);
                case RentalUnitNotFoundError:
                    errors = errors.Add("rentalUnitId", refused.Message);
                    break;
                case InvalidRentalShareError:
                    errors = errors.Add("percent", refused.Message);
                    break;
                default:
                    errors = ConditionalErrorsFor(refused);
                    break;
            }
        }

        return Render.Invalid<BudgetAdjustTriggeredRentalShareForm>(BudgetAdjustTriggeredRentalShareFormModel.For(
            year,
            line,
            triggers,
            await rentalUnitHandlers.ListAsync(cancellationToken),
            choice,
            unitText,
            percentText,
            errors));
    }

    private static async Task<IResult> RemoveTriggeredRentalShare(
        int year,
        Guid lineId,
        Guid effectId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        string what = $"the rental share of {line.Name} that follows a trigger";
        if (working is not null)
        {
            return await RemoveInProposalAsync(
                context,
                year,
                line,
                working,
                new RemovedChangeDto(ProposalChangeKind.TriggeredRentalShare, Id: effectId),
                what,
                proposalHandlers,
                cancellationToken);
        }

        UnitResult<BudgetError> removed = await planHandlers.RemoveTriggeredRentalShareAsync(year, lineId, effectId, cancellationToken);
        return removed.IsSuccess ? Saved(context, $"Removed {what}.") : Gone(context, removed.Error);
    }

    private static BudgetAdjustTriggerChoice ChoiceOf(int year, IFormCollection form, IReadOnlyList<TriggerDto> triggers, TimeProvider time) =>
        BudgetAdjustTriggerChoice.For(
            year,
            triggers,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            form["trigger"].ToString(),
            form["newName"].ToString(),
            form["newMonth"].ToString());

    // What has to happen, as an Adjust form sent it: a trigger of the year, or a new one's name and month
    private static (bool IsNew, Guid TriggerId, int NewMonth, FormErrors Errors) TriggerOf(
        string trigger,
        string newName,
        string newMonth,
        IReadOnlyList<TriggerDto> triggers,
        FormErrors errors)
    {
        if (trigger != BudgetAdjustTriggerChoice.NewTrigger)
        {
            return Guid.TryParse(trigger, out Guid id) && triggers.Any(t => t.Id == id)
                ? (false, id, 0, errors)
                : (false, Guid.Empty, 0, errors.Add("trigger", "Choose what has to happen, or add a new trigger."));
        }

        if (string.IsNullOrWhiteSpace(newName))
        {
            errors = errors.Add("newName", "Name the trigger, such as a new job.");
        }

        if (!int.TryParse(newMonth, NumberStyles.None, CultureInfo.InvariantCulture, out int month) || month is < 1 or > 12)
        {
            errors = errors.Add("newMonth", "Choose the month it is expected in.");
        }

        return (true, Guid.Empty, month, errors);
    }

    // Stages a change that follows a trigger, and the new trigger before it, as one save
    private static async Task<BudgetError?> StageFollowingAsync(
        int year,
        ProposalDto working,
        AddTriggerRequest? newTrigger,
        Func<Guid?, StageProposalChangeRequest> change,
        BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<ProposalChangeDto>, BudgetError> staged = await proposalHandlers.StageAllAsync(
            year,
            working.Id,
            newTrigger is null
                ? [_ => change(null)]
                :
                [
                    _ => new StageProposalChangeRequest(ProposalChangeKind.NewTrigger, Month: newTrigger.ExpectedMonth, Name: newTrigger.Name),
                    earlier => change(earlier[0].TriggerId)
                ],
            cancellationToken);

        return staged.IsSuccess ? null : staged.Error;
    }

    // Adds a change that follows a trigger to the plan, and the new trigger before it. Only the change saves, so when it is
    // refused neither is kept
    private static async Task<BudgetError?> AddFollowingAsync(
        int year,
        AddTriggerRequest? newTrigger,
        Func<Guid?, Task<BudgetError?>> add,
        BudgetTriggerHandlers triggerHandlers,
        CancellationToken cancellationToken)
    {
        if (newTrigger is null)
        {
            return await add(null);
        }

        Result<TriggerDto, BudgetError> trigger = await triggerHandlers.AddAsync(year, newTrigger, cancellationToken, save: false);

        return trigger.IsSuccess ? await add(trigger.Value.Id) : trigger.Error;
    }

    // Saved in the plan: say so, close the panel, and reload the frame
    private static IResult Saved(HttpContext context, string message) => Staged(context, message);
}
