using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// Deletes a year's budget from the Year tools: a panel says what goes with it, and the member types the year to
/// confirm. The form posts, because htmx sends a <c>DELETE</c> form's fields in the address.
/// </summary>
internal static class BudgetDeleteEndpoints
{
    public static RouteGroupBuilder MapBudgetDeletePages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/delete", Panel);
        budgets.MapPost("{year:int}/delete", Delete);

        return budgets;
    }

    private static async Task<IResult> Panel(
        int year,
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        BudgetDeletionDto? deletion = await handlers.GetDeletionAsync(year, cancellationToken);
        if (deletion is null)
        {
            return BudgetResponses.Gone(context, new BudgetNotFoundError(year));
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);

        return work.Lost
            ? BudgetWork.Lost(context)
            : Render.Fragment<BudgetDeletePanel>(BudgetDeletePanelModel.For(deletion, RefusalOf(deletion, work)));
    }

    private static async Task<IResult> Delete(
        int year,
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        BudgetDeletionDto? deletion = await handlers.GetDeletionAsync(year, cancellationToken);
        if (deletion is null)
        {
            return BudgetResponses.Gone(context, new BudgetNotFoundError(year));
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        BudgetDeleteFormModel model = BudgetDeleteFormModel.For(deletion, RefusalOf(deletion, work));
        if (model.Refusal is not null)
        {
            return Render.Invalid<BudgetDeleteForm>(model);
        }

        string typed = form["confirmYear"].ToString();
        if (typed.Trim() != year.ToString(CultureInfo.InvariantCulture))
        {
            return Render.Invalid<BudgetDeleteForm>(model.WithWrongYear(year, typed));
        }

        UnitResult<BudgetError> deleted = await handlers.DeleteAsync(year, cancellationToken);
        if (deleted.IsFailure)
        {
            return Render.Invalid<BudgetDeleteForm>(model with { Refusal = deleted.Error.Message });
        }

        Flash.Set(context, $"The {year.ToString(CultureInfo.InvariantCulture)} budget is deleted.");

        return Navigate.To(context, new BudgetQuery(year).Url());
    }

    // The budget's own reason comes first: stopping work on a proposal wouldn't help when it can't be deleted anyway
    private static string? RefusalOf(BudgetDeletionDto deletion, BudgetWorkState work) =>
        deletion.Refusal ?? (work.Proposal is { } working ? BudgetWork.CantDelete(working) : null);
}
