using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.AspNetCore.Mvc;
using static Menlo.Api.Ui.Budgets.BudgetResponses;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The Adjust panel's "Follows inflation". A proposal can't hold it, so it is refused while one is worked on.
/// </summary>
internal static partial class BudgetAdjustEndpoints
{
    private static async Task<IResult> InflationForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, _, _) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);

        return line is null
            ? Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)))
            : Render.Fragment<BudgetAdjustInflationForm>(BudgetAdjustInflationFormModel.For(year, line));
    }

    private static async Task<IResult> Inflation(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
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

        bool follows = form["follows"].ToString() == "true";
        if (working is not null)
        {
            return Render.Invalid<BudgetAdjustInflationForm>(
                BudgetAdjustInflationFormModel.For(year, line, follows, BudgetWork.CantHold("Following inflation", working)));
        }

        UnitResult<BudgetError> saved = await planHandlers.FollowInflationAsync(year, lineId, follows, cancellationToken);

        return saved.IsSuccess
            ? Saved(context, follows ? $"{line.Name} follows inflation." : $"{line.Name} doesn't follow inflation.")
            : Render.Invalid<BudgetAdjustInflationForm>(BudgetAdjustInflationFormModel.For(year, line, follows, saved.Error.Message));
    }
}
