using Menlo.Api.Ui.Shared;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// Answers a change that lost a race with someone else's change to the same budget. The save is refused and nothing
/// is saved, and nothing is tried again: the JSON API answers 409, and a form posted from the budget page shows a
/// toast and leaves the open panel as it is, so the person keeps what they typed, and the page reloads its budget to
/// show the other change. Submitting again checks the form against that budget.
/// </summary>
internal sealed class BudgetConflictFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (Exception exception) when (BudgetConflicts.IsConflict(exception))
        {
            return Answer(context.HttpContext);
        }
    }

    private static IResult Answer(HttpContext context)
    {
        BudgetChangedError error = new();
        if (!HxRequest.IsFragment(context.Request))
        {
            return BudgetEndpoints.Problem(error, "The budget was changed by someone else", StatusCodes.Status409Conflict);
        }

        return new HxResponse()
            .Toast(error.Message, MnlTone.Error)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }
}
