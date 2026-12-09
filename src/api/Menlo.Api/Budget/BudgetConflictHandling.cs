using Menlo.Api.Features;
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
/// <remarks>
/// One middleware for the whole app, and not an endpoint filter on each budget endpoint: a filter makes ASP.NET build a
/// slower request pipeline for every endpoint it is added to, and that showed in every host a test starts.
/// </remarks>
public static class BudgetConflictHandling
{
    /// <summary>
    /// Answers a lost race on an endpoint marked with <see cref="FeatureFlags.RequireBudgetFeature{TBuilder}"/>. Any
    /// other failure, and a failure on any other endpoint, goes on up the pipeline as it was. Call it after
    /// <see cref="FeatureFlags.UseMenloFeatureFlags"/>, so it wraps the endpoint.
    /// </summary>
    /// <param name="app">The pipeline.</param>
    /// <returns>The pipeline.</returns>
    public static IApplicationBuilder UseMenloBudgetConflicts(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (Exception exception) when (IsBudgetConflict(context, exception))
            {
                await Answer(context).ExecuteAsync(context);
            }
        });

    private static bool IsBudgetConflict(HttpContext context, Exception exception) =>
        !context.Response.HasStarted
        && context.GetEndpoint()?.Metadata.GetMetadata<RequiresFeatureMetadata>() is { Flag: PageContext.BudgetFeatureFlag }
        && BudgetConflicts.IsConflict(exception);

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
