using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The side rail's Proposals section: create a proposal, rename it, and drop it. Every action calls the handler behind
/// the JSON endpoint and raises <see cref="UiEvents.BudgetChanged"/>, so the frame reloads its list.
/// </summary>
internal static class BudgetProposalsEndpoints
{
    public static RouteGroupBuilder MapBudgetProposalPages(this RouteGroupBuilder budgets)
    {
        budgets.MapPost("{year:int}/proposals", Create);
        budgets.MapGet("{year:int}/proposals/{proposalId:guid}", Row);
        budgets.MapGet("{year:int}/proposals/{proposalId:guid}/edit", EditForm);
        budgets.MapPut("{year:int}/proposals/{proposalId:guid}", Rename);
        budgets.MapDelete("{year:int}/proposals/{proposalId:guid}", Drop);

        return budgets;
    }

    private static async Task<IResult> Create(
        int year,
        HttpContext context,
        BudgetProposalHandlers handlers,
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
        BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);

        return proposal is null
            ? Gone(context, missing!)
            : Render.Fragment<BudgetProposalRow>(BudgetProposalItem.For(year, proposal));
    }

    private static async Task<IResult> EditForm(
        int year,
        Guid proposalId,
        HttpContext context,
        BudgetProposalHandlers handlers,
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
        BudgetProposalHandlers handlers,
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

    private static async Task<IResult> Drop(
        int year,
        Guid proposalId,
        HttpContext context,
        BudgetProposalHandlers handlers,
        CancellationToken cancellationToken)
    {
        (ProposalDto? proposal, BudgetError? missing) = await FindAsync(year, proposalId, handlers, cancellationToken);
        if (proposal is null)
        {
            return Gone(context, missing!);
        }

        UnitResult<BudgetError> dropped = await handlers.DropAsync(year, proposalId, cancellationToken);

        return dropped.IsSuccess
            ? new HxResponse()
                .Toast($"Dropped {proposal.Name}.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, dropped.Error);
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
