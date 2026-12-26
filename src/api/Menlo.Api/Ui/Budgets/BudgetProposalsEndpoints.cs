using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The side rail's Proposals section: create a proposal, rename it, dismiss it, and work on it. Every action calls the
/// handler behind the JSON endpoint, or sets which proposals the member works on (see <see cref="BudgetWork"/>) or has
/// switched on (see <see cref="BudgetSwitchedOn"/>), and
/// raises <see cref="UiEvents.BudgetChanged"/>, so the frame reloads its list, its banner and its grid.
/// </summary>
internal static class BudgetProposalsEndpoints
{
    public static RouteGroupBuilder MapBudgetProposalPages(this RouteGroupBuilder budgets)
    {
        budgets.MapPost("{year:int}/agent/runs", CheckNow);
        budgets.MapPost("{year:int}/proposals", Create);
        budgets.MapGet("{year:int}/proposals/{proposalId:guid}", Row);
        budgets.MapGet("{year:int}/proposals/{proposalId:guid}/edit", EditForm);
        budgets.MapPut("{year:int}/proposals/{proposalId:guid}", Rename);
        budgets.MapDelete("{year:int}/proposals/{proposalId:guid}", Dismiss);
        budgets.MapPost("{year:int}/proposals/{proposalId:guid}/commit", Commit);
        budgets.MapDelete("{year:int}/proposals/{proposalId:guid}/changes/{changeId:guid}", TakeOut);
        budgets.MapPost("{year:int}/proposals/{proposalId:guid}/work", Work);
        budgets.MapDelete("{year:int}/proposals/work", StopWork);
        budgets.MapPost("{year:int}/proposals/{proposalId:guid}/on", SwitchOn);
        budgets.MapDelete("{year:int}/proposals/{proposalId:guid}/on", SwitchOff);
        budgets.MapDelete("{year:int}/proposals/on", SwitchOffAll);

        return budgets;
    }

    // Starts the agent's run, or joins the one that is going. It answers at once; the suggestions land in the list later
    private static async Task<IResult> CheckNow(
        int year,
        HttpContext context,
        [FromServices] BudgetAgentHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<AgentRunDto, BudgetError> run = await handlers.StartRunAsync(year, cancellationToken);
        if (run.IsFailure)
        {
            return Gone(context, run.Error);
        }

        return new HxResponse()
            .Toast("Checking the budget. Suggestions appear in Proposals when it is done.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    private static async Task<IResult> Create(
        int year,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();

        Result<ProposalDto, BudgetError> created = await handlers.CreateAsync(year, new CreateProposalRequest(name), cancellationToken);
        if (created.IsSuccess)
        {
            return new HxResponse()
                .Toast($"Created {created.Value.Name}.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        return created.Error is BudgetNotFoundError
            ? Gone(context, created.Error)
            : Render.Invalid<BudgetProposalAddForm>(BudgetProposalAddFormModel.For(year, name, ErrorsFor(created.Error)));
    }

    private static async Task<IResult> Row(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        [FromServices] BudgetPlanHandlers plans,
        [FromServices] RentalUnitHandlers rentalUnits,
        [FromServices] MemberHandlers members,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);
        if (proposal is null)
        {
            return Gone(context, missing!);
        }

        BudgetPageState state = await BudgetWork.PageAsync(context, year, plans, handlers, cancellationToken);
        ProposalConflictDto? conflict = state.Plan?.Proposals?.FirstOrDefault(p => p.Id == proposalId)?.Conflict;
        return Render.Fragment<BudgetProposalRow>(
            BudgetProposalItem.For(
                year,
                proposal,
                state.Work.Proposal?.Id == proposal.Id,
                state.On.Contains(proposalId),
                conflict,
                state.Plan,
                await rentalUnits.ListAsync(cancellationToken),
                await members.ListAsync(cancellationToken)));
    }

    private static async Task<IResult> EditForm(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);

        return proposal is null
            ? Gone(context, missing!)
            : Render.Fragment<BudgetProposalEditForm>(BudgetProposalEditFormModel.For(year, proposal));
    }

    private static async Task<IResult> Rename(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();

        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);
        if (proposal is null)
        {
            return Gone(context, missing!);
        }

        Result<ProposalDto, BudgetError> renamed = await handlers.RenameAsync(
            year,
            proposalId,
            new RenameProposalRequest(name),
            cancellationToken);
        if (renamed.IsSuccess)
        {
            return new HxResponse()
                .Toast($"Saved {renamed.Value.Name}.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        return renamed.Error is BudgetNotFoundError or ProposalNotFoundError
            ? Gone(context, renamed.Error)
            : Render.Invalid<BudgetProposalEditForm>(BudgetProposalEditFormModel.For(year, proposal, name, ErrorsFor(renamed.Error)));
    }

    private static async Task<IResult> Dismiss(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);
        if (proposal is null)
        {
            return Gone(context, missing!);
        }

        ProposalDto? working = await BudgetWork.CurrentAsync(context, year, handlers, cancellationToken);
        UnitResult<BudgetError> dismissed = await handlers.DismissAsync(year, proposalId, cancellationToken);
        if (dismissed.IsFailure)
        {
            return Gone(context, dismissed.Error);
        }

        // Dismissing the proposal being worked on sends saves back to the plan, and a dismissed one is no longer previewed
        if (working?.Id == proposalId)
        {
            BudgetWork.Stop(context, year);
        }

        await BudgetSwitchedOn.SwitchOffAsync(context, year, proposalId, cancellationToken);

        return new HxResponse()
            .Toast($"Dismissed {proposal.Name}.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    // Applies every change from the current month, as one commit, and deletes the proposal
    private static async Task<IResult> Commit(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);
        if (proposal is null)
        {
            return Gone(context, missing!);
        }

        ProposalDto? working = await BudgetWork.CurrentAsync(context, year, handlers, cancellationToken);
        Result<PlanDto, BudgetError> committed = await handlers.CommitAsync(year, proposalId, cancellationToken);
        if (committed.IsFailure)
        {
            return Gone(context, committed.Error);
        }

        // The proposal is gone, so saves go to the plan again and nothing previews it
        if (working?.Id == proposalId)
        {
            BudgetWork.Stop(context, year);
        }

        await BudgetSwitchedOn.SwitchOffAsync(context, year, proposalId, cancellationToken);

        return new HxResponse()
            .Toast($"Committed {proposal.Name}. Its changes are in the plan.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    // Removes one change from the proposal; the plan and the proposal's other changes stay
    private static async Task<IResult> TakeOut(
        int year,
        Guid proposalId,
        Guid changeId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> takenOut = await handlers.TakeOutAsync(year, proposalId, changeId, cancellationToken);
        if (takenOut.IsFailure)
        {
            return Gone(context, takenOut.Error);
        }

        return new HxResponse()
            .Toast("Took the change out of the proposal.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    // Saves are staged into the proposal from now on, for this member in this browser session
    private static async Task<IResult> Work(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);
        if (proposal is null)
        {
            return Gone(context, missing!);
        }

        if (!BudgetWork.Start(context, year, proposalId))
        {
            return new HxResponse()
                .Toast("Sign in again to work on a proposal.", MnlTone.Error)
                .NoContent(context);
        }

        return new HxResponse()
            .Toast($"Working on {proposal.Name}. Saves go into it, not the plan.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    private static async Task<IResult> StopWork(
        int year,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        ProposalDto? working = await BudgetWork.CurrentAsync(context, year, handlers, cancellationToken);
        BudgetWork.Stop(context, year);

        return new HxResponse()
            .Toast(working is null ? "Saves go to the plan." : $"Stopped working on {working.Name}. Saves go to the plan.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    // The grid previews it from now on, for this member in this browser session. Nothing is saved to the plan.
    private static async Task<IResult> SwitchOn(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);
        if (proposal is null)
        {
            await BudgetSwitchedOn.SwitchOffAsync(context, year, proposalId, cancellationToken);
            return Gone(context, missing!);
        }

        if (!await BudgetSwitchedOn.SwitchOnAsync(context, year, proposalId, cancellationToken))
        {
            return new HxResponse()
                .Toast("Sign in again to switch on a proposal.", MnlTone.Error)
                .NoContent(context);
        }

        return new HxResponse()
            .Toast($"Switched on {proposal.Name}. The grid previews it.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    private static async Task<IResult> SwitchOff(
        int year,
        Guid proposalId,
        HttpContext context,
        [FromServices] BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ProposalDto>? proposals = await handlers.ListAsync(year, cancellationToken);
        await BudgetSwitchedOn.SwitchOffAsync(context, year, proposalId, cancellationToken);
        string? name = proposals?.FirstOrDefault(p => p.Id == proposalId)?.Name;

        return new HxResponse()
            .Toast(name is null ? "Switched off." : $"Switched off {name}.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    private static IResult SwitchOffAll(int year, HttpContext context)
    {
        BudgetSwitchedOn.SwitchOffAll(context, year);

        return new HxResponse()
            .Toast("Switched off every proposal.")
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    private static async Task<(ProposalDto? Proposal, BudgetError? Missing)> FindAsync(
        int year,
        Guid proposalId,
        BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ProposalDto>? proposals = await handlers.ListAsync(year, cancellationToken);
        if (proposals is null)
        {
            return (null, new BudgetNotFoundError(year));
        }

        ProposalDto? proposal = proposals.FirstOrDefault(p => p.Id == proposalId);

        return proposal is null ? (null, new ProposalNotFoundError(new ProposalId(proposalId))) : (proposal, null);
    }

    // The proposal or budget has gone: say why and reload the frame, so the list catches up
    private static IResult Gone(HttpContext context, BudgetError error) =>
        new HxResponse()
            .Toast(error.Message, MnlTone.Error)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidProposalNameError => FormErrors.None.Add("name", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
